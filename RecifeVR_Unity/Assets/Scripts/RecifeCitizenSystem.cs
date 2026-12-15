using UnityEngine;

namespace RecifeVR
{
    /// <summary>
    /// Sistema de Barras Duplas (Vida + Bom Cidadão) e Sobrevivência Urbana do Recife Antigo.
    /// - Barra de Vida (0..100): Sobe comendo caranguejos-uçá do mangue limpo ou revitalizando prédios;
    ///   desce por fome, poluição alta na skin Capivara (0,82m), mordidas de tubarão, escorregão em lixo ou abandono cívico.
    /// - Barra de Bom Cidadão (0..100): Sobe catando lixo das ruas/mangue e revitalizando prédios ociosos;
    ///   desce quando o lixo se acumula demais na ilha, ao roubar veículos ([F]) ou atacar/morder NPCs.
    /// - Regra Crítica (< 25%): Ao cair abaixo de 25% de Bom Cidadão, aplica queda imediata de ~50% na Vida
    ///   (uma única vez por cruzamento, rearmada em >= 30%) e mantém dreno lento e contínuo de Vida enquanto < 25%.
    /// </summary>
    [DisallowMultipleComponent]
    public class RecifeCitizenSystem : MonoBehaviour
    {
        public static RecifeCitizenSystem Instance { get; private set; }

        public const float MAX_VALUE = 100f;
        public const float CRITICAL_CITIZEN_THRESHOLD = 25f;
        public const float CRITICAL_CITIZEN_REARM = 30f;

        [Header("Barras Principais (0..100)")]
        [Range(0f, 100f)] public float health = 100f;
        [Range(0f, 100f)] public float citizenIndex = 80f;

        [Header("Saciedade / Fome (0 = saciado, 100 = faminto)")]
        [Range(0f, 100f)] public float hunger = 8f;

        [Header("Estado de Alertas para o HUD")]
        public bool isCitizenCriticalActive = false;
        public bool isCapybaraPollutionDraining = false;
        public bool isStarvingDraining = false;
        public float criticalDropFlashTimer = 0f;
        public float damageFlashTimer = 0f;
        public string lastStatusWarning = "";

        private bool criticalPenaltyArmed = true;

        void Awake()
        {
            if (Instance == null) Instance = this;
            else if (Instance != this) { Destroy(this); return; }
        }

        public void ResetStatsForNewRun()
        {
            health = 100f;
            citizenIndex = 80f;
            hunger = 8f;
            criticalPenaltyArmed = true;
            isCitizenCriticalActive = false;
            isCapybaraPollutionDraining = false;
            isStarvingDraining = false;
            criticalDropFlashTimer = 0f;
            damageFlashTimer = 0f;
            lastStatusWarning = "";
        }

        public void RespawnRestoreInChaos()
        {
            health = 65f;
            hunger = 35f;
            if (citizenIndex < 32f) citizenIndex = 35f;
            criticalPenaltyArmed = true;
            isCitizenCriticalActive = false;
            damageFlashTimer = 0f;
        }

        void Update()
        {
            var player = RecifeVRPlayerController.Instance;
            var gm = RecifeGameModeManager.Instance;
            if (player == null || !player.isGameActive) return;
            if (gm != null && (!gm.HasSelectedMode || gm.isRunEnded)) return;

            float dt = Time.deltaTime;

            if (criticalDropFlashTimer > 0f) criticalDropFlashTimer = Mathf.Max(0f, criticalDropFlashTimer - dt);
            if (damageFlashTimer > 0f) damageFlashTimer = Mathf.Max(0f, damageFlashTimer - dt);

            // 1. Fome progressiva + Avisos Orgânicos (não como missão, e sim aviso natural com instruções de pesca/mangue/urubu!)
            float prevSatiety = 100f - hunger;
            hunger = Mathf.Clamp(hunger + dt * 0.20f, 0f, 100f);
            float curSatiety = 100f - hunger;

            if (prevSatiety > 60f && curSatiety <= 60f && RecifeGtaSaHudAndMenu.Instance != null)
            {
                RecifeGtaSaHudAndMenu.Instance.ShowHudToast("FICANDO COM FOME! Va pescar na beira do cais [E/J] ou cacar caranguejo no Mangue!", 5.5f);
            }

            isStarvingDraining = (hunger >= 82f);
            if (isStarvingDraining)
            {
                float starveRate = Mathf.Lerp(0.18f, 0.48f, (hunger - 82f) / 18f);
                DrainHealthContinuous(starveRate * dt, "MUITA FOME! Pesque peixe no cais [E/J] ou cace caranguejo + fale com o Urubu no Mangue!");
            }
            else if (curSatiety <= 60f && !isCitizenCriticalActive && !isCapybaraPollutionDraining)
            {
                lastStatusWarning = "FOME BATENDO: Pesque peixe no cais [E/J] ou va ao Mangue cacar caranguejo e falar com Urubu!";
            }

            // 2. Impacto do acúmulo global de lixo na Ilha e Vulnerabilidade da Capivara (0,82m)
            var eco = RecifeMangroveEcology.Instance;
            isCapybaraPollutionDraining = false;
            if (eco != null)
            {
                float globalPollution = eco.GlobalPollutionNormalized;
                float riverPollution = eco.MangrovePollutionNormalized;

                // Só reduz Bom Cidadão passivamente se a ilha ficar realmente muito suja (> 60%), e num ritmo justo
                if (globalPollution > 0.60f)
                {
                    float citizenDecay = Mathf.Lerp(0.08f, 0.28f, (globalPollution - 0.60f) / 0.40f);
                    ModifyCitizenIndex(-citizenDecay * dt, false);
                }

                // Vulnerabilidade da Capivara (Carpincho_LowPoly ou Capivara_Playable_082m)
                bool isCapy = player.IsCapybaraSkinActive();
                float capyThreat = Mathf.Max(globalPollution, riverPollution);
                if (isCapy && capyThreat > 0.62f)
                {
                    isCapybaraPollutionDraining = true;
                    float capyDrain = Mathf.Lerp(0.35f, 0.95f, (capyThreat - 0.62f) / 0.38f);
                    DrainHealthContinuous(capyDrain * dt, "CAPIVARA DOENTE PELA POLUICAO! Limpe o rio/ruas ([E])!");
                }
            }

            // 3. Regra Crítica: Conexão entre Bom Cidadão (< 25%) e Barra de Vida
            EvaluateCitizenToHealthLink(dt);
        }

        private void EvaluateCitizenToHealthLink(float dt)
        {
            if (citizenIndex >= CRITICAL_CITIZEN_REARM)
            {
                criticalPenaltyArmed = true;
            }

            if (citizenIndex < CRITICAL_CITIZEN_THRESHOLD)
            {
                isCitizenCriticalActive = true;

                // Queda moderada na Barra de Vida uma única vez ao cruzar o limite de 25%
                if (criticalPenaltyArmed)
                {
                    criticalPenaltyArmed = false;
                    float drop = Mathf.Max(health * 0.25f, 12f);
                    health = Mathf.Max(10f, health - drop);
                    criticalDropFlashTimer = 3.8f;
                    damageFlashTimer = 1.2f;
                    lastStatusWarning = "CIDADE ABANDONADA (<25%): Cate lixo [E] ou revitalize predios!";
                    if (RecifeGtaSaHudAndMenu.Instance != null)
                        RecifeGtaSaHudAndMenu.Instance.ShowHudToast("ALERTA CIVICO (<25%): Cate lixo [E] ou revitalize predios!");
                }

                // Dreno lento e contínuo enquanto permanecer abaixo de 25%
                DrainHealthContinuous(0.32f * dt, "BOM CIDADAO < 25%: Cate lixo [E] ou revitalize predios!");
            }
            else
            {
                isCitizenCriticalActive = false;
                if (!isCapybaraPollutionDraining && !isStarvingDraining && (100f - hunger) > 60f)
                    lastStatusWarning = "";
            }
        }

        private void DrainHealthContinuous(float deltaLoss, string warningMsg)
        {
            if (deltaLoss <= 0f || health <= 0f) return;
            health = Mathf.Max(0f, health - deltaLoss);
            if (!string.IsNullOrEmpty(warningMsg))
                lastStatusWarning = warningMsg;

            if (health <= 0f)
            {
                HandleZeroHealth();
            }
        }

        public void ApplyDamage(float amount, string reasonToast = null)
        {
            if (amount <= 0f || health <= 0f) return;
            var gm = RecifeGameModeManager.Instance;
            if (gm != null && gm.isRunEnded) return;

            health = Mathf.Max(0f, health - amount);
            damageFlashTimer = 0.75f;

            if (!string.IsNullOrEmpty(reasonToast) && RecifeGtaSaHudAndMenu.Instance != null)
                RecifeGtaSaHudAndMenu.Instance.ShowHudToast(reasonToast);

            if (health <= 0f)
            {
                HandleZeroHealth();
            }
        }

        public void HealAndFeedFromCrab(float healAmount = 22f, float hungerRelief = 48f)
        {
            health = Mathf.Clamp(health + healAmount, 0f, MAX_VALUE);
            hunger = Mathf.Clamp(hunger - hungerRelief, 0f, 100f);
            if ((100f - hunger) > 60f && !isCitizenCriticalActive) lastStatusWarning = "";
            if (RecifeGameModeManager.Instance != null)
                RecifeGameModeManager.Instance.RegisterCrabEaten();
        }

        public void HealAndFeedFromFish(float healAmount = 18f, float hungerRelief = 45f)
        {
            health = Mathf.Clamp(health + healAmount, 0f, MAX_VALUE);
            hunger = Mathf.Clamp(hunger - hungerRelief, 0f, 100f);
            if ((100f - hunger) > 60f && !isCitizenCriticalActive) lastStatusWarning = "";
        }

        public void RewardTrashCollected(bool fromMangrove)
        {
            float bonus = fromMangrove ? 5.0f : 3.8f;
            ModifyCitizenIndex(bonus, false);
            if (RecifeGameModeManager.Instance != null)
                RecifeGameModeManager.Instance.RegisterTrashCollected();
        }

        public void RewardBuildingRevitalized()
        {
            health = Mathf.Clamp(health + 24f, 0f, MAX_VALUE);
            hunger = Mathf.Clamp(hunger - 20f, 0f, 100f);
            ModifyCitizenIndex(22f, false);
        }

        public void PenalizeVehicleTheft()
        {
            ModifyCitizenIndex(-7.5f, true, "Roubo de veiculo (-8 Bom Cidadao)");
        }

        public void PenalizeNpcAttack(int count = 1)
        {
            if (count <= 0) return;
            ModifyCitizenIndex(-8.5f * Mathf.Min(count, 3), true, "Agressao a cidadao (-9 Bom Cidadao)");
        }

        public void ModifyCitizenIndex(float delta, bool showToast, string toastMsg = null)
        {
            citizenIndex = Mathf.Clamp(citizenIndex + delta, 0f, MAX_VALUE);
            if (showToast && !string.IsNullOrEmpty(toastMsg) && RecifeGtaSaHudAndMenu.Instance != null)
                RecifeGtaSaHudAndMenu.Instance.ShowHudToast(toastMsg);

            // Checa imediatamente o gatilho de 25% caso tenha sido uma penalidade instantânea (roubo/ataque)
            if (delta < 0f && citizenIndex < CRITICAL_CITIZEN_THRESHOLD)
                EvaluateCitizenToHealthLink(0f);
        }

        private void HandleZeroHealth()
        {
            if (RecifeGameModeManager.Instance != null)
                RecifeGameModeManager.Instance.NotifyPlayerDeath();
            else
                RespawnRestoreInChaos();
        }
    }
}

