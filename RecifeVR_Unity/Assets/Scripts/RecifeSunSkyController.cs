using UnityEngine;
using System;

namespace RecifeVR
{
    /// <summary>
    /// Controlador Dinâmico do Sol, Céu Noturno Estrelado, Lua e Relógio estilo GTA San Andreas.
    /// - Velocidade: 1 minuto do jogo = 1 segundo real (timeScale = 60, ligado por padrão).
    /// - Contagem contínua de dias da semana (DOM, SEG, TER, QUA, QUI, SEX, SAB) + relógio HH:MM no HUD.
    /// - LESTE (Azimute 144.6°): o sol nasce exatamente atrás da Coluna de Cristal de Brennand.
    /// - OESTE (Azimute 324.6°): o sol se põe atrás da Ponte Buarque de Macedo e Rio Capibaribe.
    /// - A partir das 18:00 até 05:00: céu azul-escuro profundo real com 380 estrelas 3D cintilantes e Lua cheia!
    /// </summary>
    public class RecifeSunSkyController : MonoBehaviour
    {
        public static RecifeSunSkyController Instance { get; private set; }

        public enum TimePreset
        {
            NascerDoSol_05h30 = 0,
            ManhaTropical_09h00 = 1,
            MeioDia_12h00 = 2,
            PorDoSolDourado_17h30 = 3,
            NoiteEstrelada_20h30 = 4
        }

        [Header("Relógio Dinâmico (Estilo GTA San Andreas)")]
        [Tooltip("Horário do dia em horas decimais (ex: 5.5 = 05:30, 17.67 = 17:40, 18.0 = 18:00)")]
        [Range(0f, 24f)]
        public float timeOfDay = 17.75f; // Começa às 17:45 (postes já acesos e em 15s entra a noite estrelada das 18:00!)

        public int currentDayNumber = 1;
        public int dayOfWeekIndex = 1; // 0=DOM, 1=SEG, ..., 6=SAB
        private static readonly string[] DAY_NAMES = new string[] { "DOM", "SEG", "TER", "QUA", "QUI", "SEX", "SAB" };

        public TimePreset currentPreset = TimePreset.PorDoSolDourado_17h30;

        [Tooltip("Ligado por padrão: 1 minuto do jogo passa a cada 1 segundo real (timeScale = 60)")]
        public bool autoAdvanceTime = true;
        public float timeScale = 60.0f; // 60 seg simulados (1 min jogo) por 1 seg real!
        public bool showGtaClockHud = true;

        [Header("Referências de Iluminação")]
        public Light directionalSunLight;
        public Light directionalMoonLight;

        // Cúpula Estrelada 3D, Lua 3D e Disco Solar 3D
        private GameObject nightSkyDomeRoot;
        private GameObject moonObj;
        private GameObject sunDiscObj;
        private Material starMaterial;
        private Material moonMaterial;
        private Material sunDiscMaterial;
        private Material proceduralDaySkybox;

        // Relógio 3D discreto para o Meta Quest VR
        private GameObject vrClockRoot;
        private TextMesh vrClockText;

        // Leste (+X, lado do Marco Zero / Parque das Esculturas) -> Oeste (-X, lado da Ponte Buarque / Capibaribe)
        private const float SUNRISE_AZIMUTH = 95.0f;
        private const float SUNSET_AZIMUTH = 275.0f;
        private const float DAWN_START_HOUR = 4f + (50f / 60f); // 04:50
        private const float NIGHT_START_HOUR = 18.0f;           // 18:00

        void Awake()
        {
            if (Instance == null) Instance = this;
            else if (Instance != this) { Destroy(gameObject); return; }

            FindOrSetupLights();
            EnsureDaySkybox();
            CreateNightSkyDomeAndMoon();
            CreateVrClockHud();
            ApplyTimeSettings(timeOfDay);
        }

        private void EnsureDaySkybox()
        {
            if (proceduralDaySkybox != null) return;
            Shader proc = Shader.Find("Skybox/Procedural");
            if (proc != null)
            {
                proceduralDaySkybox = new Material(proc);
                proceduralDaySkybox.name = "Mat_Procedural_Day_Sky_Recife";
            }
        }

        private void FindOrSetupLights()
        {
            if (directionalSunLight == null)
            {
                Light[] lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
                foreach (var l in lights)
                {
                    if (l.type == LightType.Directional && l.gameObject.name.Contains("Sol"))
                    {
                        directionalSunLight = l;
                        break;
                    }
                }

                if (directionalSunLight == null)
                {
                    GameObject sunGo = new GameObject("Sol_Dinamico_Recife");
                    directionalSunLight = sunGo.AddComponent<Light>();
                    directionalSunLight.type = LightType.Directional;
                    directionalSunLight.shadows = LightShadows.Soft;
                }
            }
        }

        /// <summary>
        /// Cria a cúpula noturna com 380 estrelas 3D e a Lua cheia luminosa no céu do Recife.
        /// </summary>
        private void CreateNightSkyDomeAndMoon()
        {
            if (nightSkyDomeRoot != null) return;

            nightSkyDomeRoot = new GameObject("Ceu_Noturno_Estrelas_E_Lua_Recife");
            nightSkyDomeRoot.transform.SetParent(null);
            nightSkyDomeRoot.transform.position = Vector3.zero;

            Shader unlit = Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default") ?? Shader.Find("Standard");
            starMaterial = new Material(unlit) { color = new Color(0.95f, 0.97f, 1.0f, 1f) };
            starMaterial.enableInstancing = true;

            moonMaterial = new Material(unlit) { color = new Color(0.96f, 0.95f, 0.86f, 1f) };
            sunDiscMaterial = new Material(unlit) { color = new Color(1.0f, 0.96f, 0.78f, 1f) };

            // 0. Disco Solar 3D visível durante o dia (04:50 -> 18:00: nasce no Leste/Marco Zero e se põe no Oeste)
            sunDiscObj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sunDiscObj.name = "Sol_Disco_3D_Recife";
            sunDiscObj.transform.SetParent(null);
            sunDiscObj.transform.localScale = Vector3.one * 58f;
            Destroy(sunDiscObj.GetComponent<Collider>());
            sunDiscObj.GetComponent<Renderer>().sharedMaterial = sunDiscMaterial;

            // 1. Lua Cheia 3D no céu noturno
            moonObj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            moonObj.name = "Lua_Cheia_Recife";
            moonObj.transform.SetParent(nightSkyDomeRoot.transform, false);
            moonObj.transform.localScale = Vector3.one * 44f;
            Destroy(moonObj.GetComponent<Collider>());
            moonObj.GetComponent<Renderer>().sharedMaterial = moonMaterial;

            // 2. 380 Estrelas distribuídas no hemisfério superior (raio ~1350m)
            System.Random rng = new System.Random(1537); // Fundação do Recife
            float skyRadius = 1350f;
            for (int i = 0; i < 380; i++)
            {
                float az = (float)(rng.NextDouble() * Math.PI * 2.0);
                // Elevação entre 6° e 88° acima do horizonte
                float elev = Mathf.Lerp(6f, 88f, (float)Math.Pow(rng.NextDouble(), 0.72)) * Mathf.Deg2Rad;

                Vector3 pos = new Vector3(
                    Mathf.Cos(elev) * Mathf.Sin(az),
                    Mathf.Sin(elev),
                    Mathf.Cos(elev) * Mathf.Cos(az)
                ) * skyRadius;

                float size = Mathf.Lerp(2.0f, 5.8f, (float)rng.NextDouble());
                GameObject star = GameObject.CreatePrimitive(PrimitiveType.Quad);
                star.name = $"Estrela_{i}";
                star.transform.SetParent(nightSkyDomeRoot.transform, false);
                star.transform.localPosition = pos;
                star.transform.LookAt(Vector3.zero);
                star.transform.Rotate(0f, 180f, 0f);
                star.transform.localScale = Vector3.one * size;
                Destroy(star.GetComponent<Collider>());
                star.GetComponent<Renderer>().sharedMaterial = starMaterial;
            }

            nightSkyDomeRoot.SetActive(false);
        }

        private void CreateVrClockHud()
        {
            if (vrClockRoot != null) return;
            vrClockRoot = new GameObject("GTA_Clock_VR_HUD");
            vrClockRoot.transform.SetParent(null);

            Shader unlit = Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default");
            GameObject bg = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bg.transform.SetParent(vrClockRoot.transform, false);
            bg.transform.localScale = new Vector3(0.42f, 0.14f, 0.01f);
            Destroy(bg.GetComponent<Collider>());
            bg.GetComponent<Renderer>().sharedMaterial = new Material(unlit) { color = new Color(0.02f, 0.04f, 0.09f, 0.82f) };

            GameObject txtGo = new GameObject("GTA_Clock_VR_Text");
            txtGo.transform.SetParent(vrClockRoot.transform, false);
            txtGo.transform.localPosition = new Vector3(0f, 0f, -0.01f);
            txtGo.transform.localScale = Vector3.one * 0.016f;
            vrClockText = txtGo.AddComponent<TextMesh>();
            vrClockText.alignment = TextAlignment.Center;
            vrClockText.anchor = TextAnchor.MiddleCenter;
            vrClockText.fontSize = 24;
            vrClockText.fontStyle = FontStyle.Bold;
            vrClockText.color = new Color(0.98f, 0.94f, 0.78f);

            vrClockRoot.SetActive(false);
        }

        void Update()
        {
            if (autoAdvanceTime)
            {
                // 1 minuto do jogo = 1 segundo real quando timeScale = 60
                timeOfDay += (Time.deltaTime * timeScale) / 3600f;
                if (timeOfDay >= 24f)
                {
                    timeOfDay -= 24f;
                    currentDayNumber++;
                    dayOfWeekIndex = (dayOfWeekIndex + 1) % 7;
                }
                SyncNearestPreset();
                ApplyTimeSettings(timeOfDay);
            }

            // Mantém a cúpula estrelada e o disco solar centralizados no observador para parallax infinito
            if (Camera.main != null)
            {
                if (nightSkyDomeRoot != null && nightSkyDomeRoot.activeSelf)
                    nightSkyDomeRoot.transform.position = Camera.main.transform.position;
            }

            UpdateVrClockDisplay();
        }

        private void UpdateVrClockDisplay()
        {
            if (vrClockRoot == null || vrClockText == null) return;
            // Quando a HUD unificada GTA SA está ativa, ela renderiza o relógio/HUD no VR
            bool showVr = showGtaClockHud && UnityEngine.XR.XRSettings.isDeviceActive && Camera.main != null && RecifeGtaSaHudAndMenu.Instance == null;
            vrClockRoot.SetActive(showVr);
            if (!showVr) return;

            Transform cam = Camera.main.transform;
            Vector3 target = cam.position + cam.forward * 1.45f + cam.right * 0.48f + cam.up * 0.34f;
            vrClockRoot.transform.position = Vector3.Lerp(vrClockRoot.transform.position, target, Time.deltaTime * 8f);
            vrClockRoot.transform.rotation = Quaternion.LookRotation(vrClockRoot.transform.position - cam.position, Vector3.up);

            vrClockText.text = $"{GetDayClockShort()}\nDIA {currentDayNumber}";
        }

        public void SetPreset(TimePreset preset)
        {
            currentPreset = preset;
            switch (preset)
            {
                case TimePreset.NascerDoSol_05h30: timeOfDay = 5.5f; break;
                case TimePreset.ManhaTropical_09h00: timeOfDay = 9.0f; break;
                case TimePreset.MeioDia_12h00: timeOfDay = 12.0f; break;
                case TimePreset.PorDoSolDourado_17h30: timeOfDay = 17.5f; break;
                case TimePreset.NoiteEstrelada_20h30: timeOfDay = 20.5f; break;
            }
            ApplyTimeSettings(timeOfDay);
        }

        public void SetTimeOfDay(float hours)
        {
            timeOfDay = Mathf.Repeat(hours, 24f);
            SyncNearestPreset();
            ApplyTimeSettings(timeOfDay);
        }

        public void AdjustTime(float deltaHours) => SetTimeOfDay(timeOfDay + deltaHours);

        private void SyncNearestPreset()
        {
            if (timeOfDay >= DAWN_START_HOUR && timeOfDay < 7.5f) currentPreset = TimePreset.NascerDoSol_05h30;
            else if (timeOfDay >= 7.5f && timeOfDay < 11.0f) currentPreset = TimePreset.ManhaTropical_09h00;
            else if (timeOfDay >= 11.0f && timeOfDay < 15.5f) currentPreset = TimePreset.MeioDia_12h00;
            else if (timeOfDay >= 15.5f && timeOfDay < NIGHT_START_HOUR) currentPreset = TimePreset.PorDoSolDourado_17h30;
            else currentPreset = TimePreset.NoiteEstrelada_20h30;
        }

        public void CycleNextPreset()
        {
            int next = ((int)currentPreset + 1) % 5;
            SetPreset((TimePreset)next);
        }

        public string GetDayClockShort()
        {
            int hours = Mathf.FloorToInt(timeOfDay) % 24;
            int minutes = Mathf.FloorToInt((timeOfDay - Mathf.FloorToInt(timeOfDay)) * 60f);
            return $"{DAY_NAMES[dayOfWeekIndex % 7]}  {hours:D2}:{minutes:D2}";
        }

        public string GetCurrentTimeFormatted()
        {
            int hours = Mathf.FloorToInt(timeOfDay) % 24;
            int minutes = Mathf.FloorToInt((timeOfDay - Mathf.FloorToInt(timeOfDay)) * 60f);
            string desc;
            if (timeOfDay >= DAWN_START_HOUR && timeOfDay < 6.75f) desc = "Amanhecer (Leste/Marco Zero)";
            else if (timeOfDay >= 6.75f && timeOfDay < 11.0f) desc = "Manhã Tropical";
            else if (timeOfDay >= 11.0f && timeOfDay < 15.5f) desc = "Meio-Dia Solar";
            else if (timeOfDay >= 15.5f && timeOfDay < NIGHT_START_HOUR) desc = "Pôr do Sol (Oeste/Ponte)";
            else desc = "Noite Estrelada";
            return $"{DAY_NAMES[dayOfWeekIndex % 7]} {hours:D2}:{minutes:D2} ({desc})";
        }

        public string GetSunAngleSummary()
        {
            if (timeOfDay >= DAWN_START_HOUR && timeOfDay < NIGHT_START_HOUR)
            {
                float tDay = (timeOfDay - DAWN_START_HOUR) / (NIGHT_START_HOUR - DAWN_START_HOUR);
                float elev = Mathf.Sin(tDay * Mathf.PI) * 82.0f;
                float azim = Mathf.Lerp(SUNRISE_AZIMUTH, SUNSET_AZIMUTH, tDay);
                return $"Sol Elev: {elev:F0}° | Azim: {azim:F0}°";
            }
            return "Noite Escura | Lua & Estrelas";
        }

        public bool IsNight() => timeOfDay < DAWN_START_HOUR || timeOfDay >= NIGHT_START_HOUR;

        /// <summary>
        /// Ciclo real de 24h:
        /// - 18:00 às 04:50: Noite escura azul-marinho profundo + 380 estrelas 3D + Lua cheia.
        /// - 04:50 às 18:00: Sol nasce no Leste (Marco Zero), cruza o céu azul claro e se põe no Oeste trazendo a Lua!
        /// </summary>
        public void ApplyTimeSettings(float hours)
        {
            if (directionalSunLight == null) return;
            EnsureDaySkybox();

            float sunElevation;
            float sunAzimuth;
            Color sunColor;
            float sunIntensity;
            Color skyAmbient;
            Color equatorAmbient;
            Color groundAmbient;
            Color fogColor;
            Color skyClearColor;
            float fogStart;
            float fogEnd;

            bool isDeepNight = (hours >= NIGHT_START_HOUR || hours < DAWN_START_HOUR);
            Camera activeCam = Camera.main ?? FindFirstObjectByType<Camera>();

            if (!isDeepNight)
            {
                // PERÍODO DIURNO (04:50 às 17:59): Nascente no Leste (Marco Zero) -> Poente no Oeste (Ponte Buarque)
                float tDay = Mathf.Clamp01((hours - DAWN_START_HOUR) / (NIGHT_START_HOUR - DAWN_START_HOUR));
                sunElevation = Mathf.Max(2f, Mathf.Sin(tDay * Mathf.PI) * 82.0f);
                sunAzimuth = Mathf.Lerp(SUNRISE_AZIMUTH, SUNSET_AZIMUTH, tDay);

                float skyExposure = 1.25f;
                float skyAtmos = 0.85f;
                Color skyTint = new Color(0.36f, 0.62f, 0.94f);
                Color skyGround = new Color(0.38f, 0.44f, 0.50f);

                if (hours < 6.5f)
                {
                    // Amanhecer (04:50 -> 06:30): sai do azul-aurora para o laranja dourado e clareia o céu!
                    float factor = Mathf.Clamp01((hours - DAWN_START_HOUR) / (6.5f - DAWN_START_HOUR));
                    sunColor = Color.Lerp(new Color(1.0f, 0.45f, 0.18f), new Color(1.0f, 0.88f, 0.68f), factor);
                    sunIntensity = Mathf.Lerp(0.55f, 1.25f, factor);
                    skyAmbient = Color.Lerp(new Color(0.24f, 0.28f, 0.48f), new Color(0.56f, 0.72f, 0.92f), factor);
                    equatorAmbient = Color.Lerp(new Color(0.88f, 0.52f, 0.34f), new Color(0.82f, 0.78f, 0.74f), factor);
                    groundAmbient = Color.Lerp(new Color(0.22f, 0.20f, 0.22f), new Color(0.38f, 0.36f, 0.34f), factor);
                    fogColor = Color.Lerp(new Color(0.65f, 0.48f, 0.46f), new Color(0.72f, 0.82f, 0.94f), factor);
                    skyClearColor = Color.Lerp(new Color(0.22f, 0.30f, 0.56f, 1f), new Color(0.42f, 0.70f, 0.96f, 1f), factor);
                    skyTint = Color.Lerp(new Color(0.65f, 0.46f, 0.42f), new Color(0.38f, 0.64f, 0.94f), factor);
                    skyAtmos = Mathf.Lerp(1.65f, 0.95f, factor);
                    skyExposure = Mathf.Lerp(0.85f, 1.25f, factor);
                    fogStart = 220f;
                    fogEnd = 1600f;
                }
                else if (hours < 16.0f)
                {
                    // Manhã Tropical e Meio-Dia (06:30 -> 16:00): Céu azul celeste bem claro!
                    sunColor = new Color(1.0f, 0.98f, 0.92f);
                    sunIntensity = 1.38f;
                    skyAmbient = new Color(0.60f, 0.76f, 0.95f);
                    equatorAmbient = new Color(0.72f, 0.76f, 0.82f);
                    groundAmbient = new Color(0.42f, 0.40f, 0.38f);
                    fogColor = new Color(0.68f, 0.83f, 0.96f);
                    skyClearColor = new Color(0.35f, 0.67f, 0.96f, 1f); // Azul céu tropical claro!
                    skyTint = new Color(0.32f, 0.62f, 0.96f);
                    skyAtmos = 0.80f;
                    skyExposure = 1.30f;
                    fogStart = 450f;
                    fogEnd = 2200f;
                }
                else
                {
                    // Entardecer / Pôr do Sol (16:00 -> 18:00): apenas o céu escurece gradualmente; prédios continuam claros e coloridos!
                    float factor = Mathf.Clamp01((hours - 16.0f) / 2.0f);
                    sunColor = Color.Lerp(new Color(1.0f, 0.92f, 0.76f), new Color(0.98f, 0.95f, 0.90f), factor);
                    sunIntensity = Mathf.Lerp(1.30f, 0.88f, factor);
                    skyAmbient = Color.Lerp(new Color(0.60f, 0.74f, 0.92f), new Color(0.68f, 0.70f, 0.76f), factor);
                    equatorAmbient = Color.Lerp(new Color(0.82f, 0.78f, 0.72f), new Color(0.76f, 0.75f, 0.74f), factor);
                    groundAmbient = Color.Lerp(new Color(0.40f, 0.38f, 0.36f), new Color(0.48f, 0.46f, 0.44f), factor);
                    fogColor = Color.Lerp(new Color(0.76f, 0.78f, 0.86f), new Color(0.02f, 0.04f, 0.10f), factor);
                    skyClearColor = Color.Lerp(new Color(0.38f, 0.64f, 0.92f, 1f), new Color(0.05f, 0.07f, 0.18f, 1f), factor);
                    skyTint = Color.Lerp(new Color(0.42f, 0.60f, 0.88f), new Color(0.55f, 0.28f, 0.22f), factor);
                    skyAtmos = Mathf.Lerp(0.95f, 2.0f, factor);
                    skyExposure = Mathf.Lerp(1.22f, 0.42f, factor);
                    fogStart = Mathf.Lerp(450f, 900f, factor);
                    fogEnd = 2400f;
                }

                // Direção da luz solar (vindo do Sol para a cidade)
                directionalSunLight.transform.rotation = Quaternion.Euler(sunElevation, sunAzimuth + 180f, 0f);
                directionalSunLight.color = sunColor;
                directionalSunLight.intensity = sunIntensity;
                directionalSunLight.enabled = true;

                // Aplica Skybox Procedural diurno + cor de fundo clara de fallback (NUNCA fica preto de dia!)
                if (proceduralDaySkybox != null)
                {
                    proceduralDaySkybox.SetColor("_SkyTint", skyTint);
                    proceduralDaySkybox.SetColor("_GroundColor", skyGround);
                    proceduralDaySkybox.SetFloat("_AtmosphereThickness", skyAtmos);
                    proceduralDaySkybox.SetFloat("_Exposure", skyExposure);
                    proceduralDaySkybox.SetFloat("_SunSize", 0.055f);
                    RenderSettings.skybox = proceduralDaySkybox;
                    RenderSettings.sun = directionalSunLight;
                }
                else
                {
                    RenderSettings.skybox = null;
                }

                if (activeCam != null)
                {
                    activeCam.clearFlags = (proceduralDaySkybox != null) ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
                    activeCam.backgroundColor = skyClearColor;
                }

                // Oculta estrelas/Lua e posiciona o Disco Solar 3D no céu (nascendo no Leste / Marco Zero!)
                if (nightSkyDomeRoot != null)
                    nightSkyDomeRoot.SetActive(false);

                if (sunDiscObj != null)
                {
                    sunDiscObj.SetActive(true);
                    float sElevRad = sunElevation * Mathf.Deg2Rad;
                    float sAzRad = sunAzimuth * Mathf.Deg2Rad;
                    Vector3 sunDir = new Vector3(
                        Mathf.Cos(sElevRad) * Mathf.Sin(sAzRad),
                        Mathf.Sin(sElevRad),
                        Mathf.Cos(sElevRad) * Mathf.Cos(sAzRad)
                    );
                    Vector3 camOrigin = (activeCam != null) ? activeCam.transform.position : Vector3.zero;
                    sunDiscObj.transform.position = camOrigin + sunDir * 1250f;
                    if (sunDiscMaterial != null)
                        sunDiscMaterial.color = Color.Lerp(sunColor, Color.white, 0.45f);
                }
            }
            else
            {
                // NOITE (18:00 às 04:49) — APENAS o céu fica azul-escuro profundo com Estrelas 3D + Lua;
                // TODOS os prédios, fachadas e ruas permanecem bem iluminados e com suas cores vivas!
                float nightDuration = (24f - NIGHT_START_HOUR) + DAWN_START_HOUR; // 10h50m
                float nightHours = (hours >= NIGHT_START_HOUR) ? (hours - NIGHT_START_HOUR) : (hours + (24f - NIGHT_START_HOUR));
                float tNight = Mathf.Clamp01(nightHours / nightDuration);

                float moonElev = Mathf.Lerp(28f, 70f, Mathf.Sin(tNight * Mathf.PI));
                float moonAzim = Mathf.Lerp(105f, 285f, tNight);

                sunColor = new Color(0.98f, 0.95f, 0.90f); // Mantém as cores reais e vivas dos edifícios!
                sunIntensity = 0.88f;
                skyAmbient = new Color(0.68f, 0.70f, 0.76f);
                equatorAmbient = new Color(0.76f, 0.75f, 0.74f);
                groundAmbient = new Color(0.48f, 0.46f, 0.44f);
                fogColor = new Color(0.012f, 0.024f, 0.075f);
                fogStart = 1200f; // Sem neblina escurecendo os prédios da ilha!
                fogEnd = 3000f;

                directionalSunLight.transform.rotation = Quaternion.Euler(moonElev, moonAzim + 180f, 0f);
                directionalSunLight.color = sunColor;
                directionalSunLight.intensity = sunIntensity;
                directionalSunLight.enabled = true;

                // Céu azul-escuro profundo REAL (desativa o skybox claro do Unity para não clarear o horizonte!)
                RenderSettings.skybox = null;
                if (activeCam != null)
                {
                    activeCam.clearFlags = CameraClearFlags.SolidColor;
                    activeCam.backgroundColor = new Color(0.012f, 0.024f, 0.075f, 1f); // Azul noturno profundo
                }

                if (sunDiscObj != null)
                    sunDiscObj.SetActive(false);

                // Ativa estrelas 3D e posiciona a Lua Cheia no céu
                if (nightSkyDomeRoot != null)
                {
                    nightSkyDomeRoot.SetActive(true);
                    if (activeCam != null)
                        nightSkyDomeRoot.transform.position = activeCam.transform.position;
                    if (moonObj != null)
                    {
                        float mElevRad = moonElev * Mathf.Deg2Rad;
                        float mAzRad = moonAzim * Mathf.Deg2Rad;
                        moonObj.transform.localPosition = new Vector3(
                            Mathf.Cos(mElevRad) * Mathf.Sin(mAzRad),
                            Mathf.Sin(mElevRad),
                            Mathf.Cos(mElevRad) * Mathf.Cos(mAzRad)
                        ) * 1280f;
                    }
                }
            }

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = skyAmbient;
            RenderSettings.ambientEquatorColor = equatorAmbient;
            RenderSettings.ambientGroundColor = groundAmbient;

            RenderSettings.fog = !isDeepNight; // À noite, desativa fog para nenhum prédio distante ficar escuro!
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = fogColor;
            RenderSettings.fogStartDistance = fogStart;
            RenderSettings.fogEndDistance = fogEnd;
        }

        // =========================================================================
        // HUD DE RELÓGIO & DIA ESTILO GTA SAN ANDREAS (Canto Superior Direito)
        // =========================================================================

        void OnGUI()
        {
            if (!showGtaClockHud || UnityEngine.XR.XRSettings.isDeviceActive) return;
            // Quando a HUD unificada GTA San Andreas está ativa, ela renderiza o relógio no topo direito
            if (RecifeGtaSaHudAndMenu.Instance != null) return;

            float boxW = 195f, boxH = 62f;
            float x = Screen.width - boxW - 18f;
            float y = 14f;

            // Fundo semi-transparente escuro
            Color prev = GUI.color;
            GUI.color = new Color(0.02f, 0.04f, 0.09f, 0.78f);
            GUI.DrawTexture(new Rect(x, y, boxW, boxH), Texture2D.whiteTexture);
            GUI.color = prev;

            // Texto principal estilo GTA San Andreas (DIA DA SEMANA + HH:MM)
            GUIStyle clockStyle = new GUIStyle(GUI.skin.label);
            clockStyle.fontSize = 24;
            clockStyle.fontStyle = FontStyle.Bold;
            clockStyle.alignment = TextAnchor.UpperRight;
            clockStyle.normal.textColor = new Color(0.98f, 0.94f, 0.78f);

            GUIStyle subStyle = new GUIStyle(GUI.skin.label);
            subStyle.fontSize = 12;
            subStyle.fontStyle = FontStyle.Bold;
            subStyle.alignment = TextAnchor.LowerRight;
            subStyle.normal.textColor = IsNight() ? new Color(0.55f, 0.78f, 1.0f) : new Color(1.0f, 0.82f, 0.35f);

            // Sombra preta estilo contorno GTA
            GUIStyle shadowStyle = new GUIStyle(clockStyle);
            shadowStyle.normal.textColor = Color.black;
            GUI.Label(new Rect(x + 2, y + 6, boxW - 12, 34), GetDayClockShort(), shadowStyle);
            GUI.Label(new Rect(x, y + 4, boxW - 12, 34), GetDayClockShort(), clockStyle);

            string phase = IsNight() ? $"DIA {currentDayNumber} • NOITE" : (timeOfDay >= 17.66f ? $"DIA {currentDayNumber} • LUZES ON" : $"DIA {currentDayNumber} • DIA");
            GUI.Label(new Rect(x, y + 34, boxW - 12, 22), phase, subStyle);
        }
    }
}
