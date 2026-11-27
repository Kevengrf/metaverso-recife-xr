using UnityEngine;
using System;
using System.Collections;

namespace RecifeVR
{
    /// <summary>
    /// Transição Cinematográfica "Sky-Cam" estilo GTA V (Nuvens -> Ilha do Recife -> Jogador).
    /// - Abertura do Jogo: começa a ~340m de altitude mostrando toda a Ilha do Recife, faz 3 saltos de zoom
    ///   escalonados com efeito sonoro grave procedural ("THUMP!") e flash suave, e mergulha suavemente até o jogador.
    /// - Teleportes Rápidos: sobe em 2 saltos, cruza pelo céu até o novo ponto turístico e desce em 3 saltos.
    /// - Conforto VR (Meta Quest 3S): mantém o horizonte nivelado sem forçar inclinação na cabeça (o usuário olha
    ///   livremente em 360° para baixo) e usa flash suave de transição para evitar motion sickness.
    /// - Desktop: aplica inclinação top-down clássica do GTA V (78° -> 65° -> 48° -> 0°) automaticamente.
    /// </summary>
    public class RecifeGTACameraTransition : MonoBehaviour
    {
        public static RecifeGTACameraTransition Instance { get; private set; }

        [Header("Estado da Transição")]
        public bool isTransitioning { get; private set; } = false;
        public bool hasPlayedIntro { get; private set; } = false;

        [Header("Altitudes dos Estágios GTA V (metros)")]
        public float stage1Height = 340f;
        public float stage2Height = 135f;
        public float stage3Height = 36f;

        private AudioSource audioSource;
        private AudioClip thumpClip;
        private AudioClip landWhooshClip;

        // Flash/fade cinematográfico entre cortes (funciona em VR via quad na câmera e em Desktop via OnGUI)
        private float flashAlpha = 0f;
        private Color flashColor = new Color(0.05f, 0.08f, 0.14f, 1f);
        private Renderer vrFlashRenderer;
        private Material vrFlashMaterial;

        private Coroutine activeRoutine;
        private RecifeVRPlayerController playerCtrl;
        private CharacterController cc;

        void Awake()
        {
            if (Instance == null) Instance = this;
            else if (Instance != this) { Destroy(gameObject); return; }

            playerCtrl = GetComponent<RecifeVRPlayerController>();
            cc = GetComponent<CharacterController>();

            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 0f; // 2D estéreo cinematográfico
            audioSource.volume = 0.75f;

            thumpClip = CreateProceduralThumpClip(0.38f, 118f, 34f);
            landWhooshClip = CreateProceduralWhooshClip(0.75f);
        }

        private void EnsureVrFlashQuad()
        {
            if (vrFlashRenderer != null) return;
            Camera cam = Camera.main;
            if (cam == null) return;

            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "GTA_Transition_VR_Flash";
            quad.transform.SetParent(cam.transform, false);
            quad.transform.localPosition = new Vector3(0f, 0f, 0.22f);
            quad.transform.localScale = new Vector3(1.2f, 1.2f, 1f);
            Destroy(quad.GetComponent<Collider>());

            Shader s = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent") ?? Shader.Find("Standard");
            vrFlashMaterial = new Material(s);
            vrFlashMaterial.color = new Color(flashColor.r, flashColor.g, flashColor.b, 0f);

            vrFlashRenderer = quad.GetComponent<Renderer>();
            vrFlashRenderer.sharedMaterial = vrFlashMaterial;
            vrFlashRenderer.enabled = false;
        }

        /// <summary>
        /// Transição de abertura ao iniciar o jogo: começa nas nuvens sobre a Ilha do Recife e desce em 3 saltos até o jogador.
        /// </summary>
        public void PlayIntroDrop(Vector3 targetPos, float targetYaw, Action onComplete = null)
        {
            hasPlayedIntro = true;
            if (activeRoutine != null) StopCoroutine(activeRoutine);
            activeRoutine = StartCoroutine(IntroDropRoutine(targetPos, targetYaw, onComplete));
        }

        /// <summary>
        /// Transição de teleporte estilo troca de personagem do GTA V: sobe -> cruza a ilha -> desce em 3 saltos.
        /// </summary>
        public void PlayTeleportSwitch(Vector3 fromPos, Vector3 toPos, float targetYaw, Action onComplete = null)
        {
            if (activeRoutine != null) StopCoroutine(activeRoutine);
            activeRoutine = StartCoroutine(TeleportSwitchRoutine(fromPos, toPos, targetYaw, onComplete));
        }

        private IEnumerator IntroDropRoutine(Vector3 targetPos, float targetYaw, Action onComplete)
        {
            isTransitioning = true;
            EnsureVrFlashQuad();
            if (cc != null) cc.enabled = false;

            bool isVR = UnityEngine.XR.XRSettings.isDeviceActive;
            Transform camT = (playerCtrl != null && playerCtrl.cameraTransform != null) ? playerCtrl.cameraTransform : Camera.main?.transform;

            // Estágio 1: Vista Satélite da Ilha do Recife (~340m)
            SetFlash(0.85f);
            PlayThump(0.85f);
            Vector3 p1 = targetPos + new Vector3(28f, stage1Height, -22f);
            transform.position = p1;
            transform.rotation = Quaternion.Euler(0f, targetYaw, 0f);
            if (!isVR && camT != null) camT.localRotation = Quaternion.Euler(78f, 0f, 0f);

            yield return DriftAndFadeFlash(p1, p1 + new Vector3(-6f, -8f, 5f), 0.78f);

            // Estágio 2: Zoom Intermediário sobre o Bairro (~135m)
            SetFlash(0.75f);
            PlayThump(0.95f);
            Vector3 p2 = targetPos + new Vector3(12f, stage2Height, -10f);
            transform.position = p2;
            if (!isVR && camT != null) camT.localRotation = Quaternion.Euler(66f, 0f, 0f);

            yield return DriftAndFadeFlash(p2, p2 + new Vector3(-4f, -6f, 3f), 0.56f);

            // Estágio 3: Zoom Baixo sobre os Telhados (~36m)
            SetFlash(0.65f);
            PlayThump(1.0f);
            Vector3 p3 = targetPos + new Vector3(4f, stage3Height, -3f);
            transform.position = p3;
            if (!isVR && camT != null) camT.localRotation = Quaternion.Euler(46f, 0f, 0f);

            yield return DriftAndFadeFlash(p3, p3 + new Vector3(-1.5f, -3f, 1.2f), 0.48f);

            // Estágio Final: Mergulho suave (ease-out cúbico) até o nível do jogador
            if (landWhooshClip != null && audioSource != null)
                audioSource.PlayOneShot(landWhooshClip, 0.7f);

            Vector3 startFinal = transform.position;
            Quaternion startCamRot = (!isVR && camT != null) ? camT.localRotation : Quaternion.identity;
            float duration = 0.85f;
            float elapsed = 0f;

            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                float ease = 1f - Mathf.Pow(1f - t, 3f); // Ease-out suave

                transform.position = Vector3.Lerp(startFinal, targetPos, ease);
                if (!isVR && camT != null)
                {
                    camT.localRotation = Quaternion.Slerp(startCamRot, Quaternion.identity, ease);
                }
                yield return null;
            }

            FinishTransition(targetPos, targetYaw, isVR, camT, onComplete);
        }

        private IEnumerator TeleportSwitchRoutine(Vector3 fromPos, Vector3 toPos, float targetYaw, Action onComplete)
        {
            isTransitioning = true;
            EnsureVrFlashQuad();
            if (cc != null) cc.enabled = false;

            bool isVR = UnityEngine.XR.XRSettings.isDeviceActive;
            Transform camT = (playerCtrl != null && playerCtrl.cameraTransform != null) ? playerCtrl.cameraTransform : Camera.main?.transform;

            // Subida 1 (45m acima da posição atual)
            SetFlash(0.65f);
            PlayThump(0.8f);
            Vector3 up1 = fromPos + Vector3.up * 45f;
            transform.position = up1;
            if (!isVR && camT != null) camT.localRotation = Quaternion.Euler(52f, 0f, 0f);
            yield return DriftAndFadeFlash(up1, up1 + Vector3.up * 8f, 0.36f);

            // Subida 2 (190m) e deslocamento aéreo até o novo destino
            SetFlash(0.75f);
            PlayThump(0.9f);
            Vector3 skyFrom = fromPos + Vector3.up * 190f;
            Vector3 skyTo = toPos + Vector3.up * 190f;
            transform.position = skyFrom;
            if (!isVR && camT != null) camT.localRotation = Quaternion.Euler(74f, 0f, 0f);
            yield return DriftAndFadeFlash(skyFrom, skyTo, 0.72f);

            // Descida 1 (75m sobre o destino)
            SetFlash(0.70f);
            PlayThump(0.95f);
            Vector3 d1 = toPos + new Vector3(6f, 75f, -6f);
            transform.position = d1;
            transform.rotation = Quaternion.Euler(0f, targetYaw, 0f);
            if (!isVR && camT != null) camT.localRotation = Quaternion.Euler(58f, 0f, 0f);
            yield return DriftAndFadeFlash(d1, d1 + Vector3.down * 6f, 0.42f);

            // Descida Final suave até o destino
            SetFlash(0.50f);
            PlayThump(1.0f);
            if (landWhooshClip != null && audioSource != null)
                audioSource.PlayOneShot(landWhooshClip, 0.65f);

            Vector3 startFinal = toPos + new Vector3(2f, 24f, -2f);
            transform.position = startFinal;
            Quaternion startCamRot = (!isVR && camT != null) ? Quaternion.Euler(36f, 0f, 0f) : Quaternion.identity;
            float duration = 0.70f;
            float elapsed = 0f;

            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                float ease = 1f - Mathf.Pow(1f - t, 3f);

                transform.position = Vector3.Lerp(startFinal, toPos, ease);
                if (!isVR && camT != null)
                    camT.localRotation = Quaternion.Slerp(startCamRot, Quaternion.identity, ease);
                SetFlash(Mathf.Lerp(0.50f, 0f, Mathf.Clamp01(t * 3f)));
                yield return null;
            }

            FinishTransition(toPos, targetYaw, isVR, camT, onComplete);
        }

        private IEnumerator DriftAndFadeFlash(Vector3 a, Vector3 b, float duration)
        {
            float startFlash = flashAlpha;
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                transform.position = Vector3.Lerp(a, b, t);

                // Flash some rápido nos primeiros 0.16s (corte seco característico do GTA V)
                float flashT = Mathf.Clamp01(elapsed / 0.16f);
                SetFlash(Mathf.Lerp(startFlash, 0f, flashT));
                yield return null;
            }
            SetFlash(0f);
        }

        private void FinishTransition(Vector3 targetPos, float targetYaw, bool isVR, Transform camT, Action onComplete)
        {
            // Garante pouso seguro acima do pavimento/ponte (nunca abaixo do mapa)
            float safeY = Mathf.Max(targetPos.y, 0.45f);
            if (Physics.Raycast(new Vector3(targetPos.x, 45f, targetPos.z), Vector3.down, out RaycastHit hit, 80f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider != null && hit.collider.transform.root != transform)
                    safeY = Mathf.Max(safeY, hit.point.y + 0.25f);
            }
            targetPos.y = safeY;

            transform.position = targetPos;
            transform.rotation = Quaternion.Euler(0f, targetYaw, 0f);
            if (!isVR && camT != null) camT.localRotation = Quaternion.identity;

            SetFlash(0f);
            if (cc != null) cc.enabled = true;
            isTransitioning = false;
            activeRoutine = null;
            onComplete?.Invoke();
        }

        private void SetFlash(float alpha)
        {
            flashAlpha = Mathf.Clamp01(alpha);
            if (vrFlashRenderer != null && vrFlashMaterial != null)
            {
                bool show = UnityEngine.XR.XRSettings.isDeviceActive && flashAlpha > 0.01f;
                vrFlashRenderer.enabled = show;
                if (show)
                {
                    vrFlashMaterial.color = new Color(flashColor.r, flashColor.g, flashColor.b, flashAlpha);
                }
            }
        }

        private void PlayThump(float volumeScale)
        {
            if (audioSource != null && thumpClip != null)
            {
                audioSource.PlayOneShot(thumpClip, volumeScale);
            }
        }

        /// <summary>
        /// Sintetiza em memória o grave icônico "THUMP!" dos saltos de câmera do GTA V.
        /// </summary>
        private AudioClip CreateProceduralThumpClip(float durationSec, float startFreq, float endFreq)
        {
            int sampleRate = 44100;
            int samples = Mathf.CeilToInt(sampleRate * durationSec);
            float[] data = new float[samples];
            float phase = 0f;

            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / samples;
                float freq = Mathf.Lerp(startFreq, endFreq, Mathf.Pow(t, 0.45f));
                phase += 2f * Mathf.PI * freq / sampleRate;

                float attack = Mathf.Clamp01(t / 0.03f);
                float decay = Mathf.Exp(-t * 7.5f);
                float sub = Mathf.Sin(phase) * 0.85f + Mathf.Sin(phase * 0.5f) * 0.35f;
                data[i] = Mathf.Clamp(sub * attack * decay, -1f, 1f);
            }

            AudioClip clip = AudioClip.Create("GTA_SkyCam_Thump", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>
        /// Sintetiza o som suave de vento/mergulho final ao aterrissar no personagem.
        /// </summary>
        private AudioClip CreateProceduralWhooshClip(float durationSec)
        {
            int sampleRate = 44100;
            int samples = Mathf.CeilToInt(sampleRate * durationSec);
            float[] data = new float[samples];
            System.Random rng = new System.Random(1912);
            float lp = 0f;

            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / samples;
                float env = Mathf.Sin(t * Mathf.PI) * (1f - t * 0.4f);
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                // Filtro passa-baixa dinâmico para som de brisa/mergulho
                float cutoff = Mathf.Lerp(0.08f, 0.015f, t);
                lp += (white - lp) * cutoff;
                data[i] = Mathf.Clamp(lp * env * 1.4f, -1f, 1f);
            }

            AudioClip clip = AudioClip.Create("GTA_SkyCam_Whoosh", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        void OnGUI()
        {
            if (UnityEngine.XR.XRSettings.isDeviceActive || flashAlpha <= 0.01f) return;

            Color prev = GUI.color;
            GUI.color = new Color(flashColor.r, flashColor.g, flashColor.b, flashAlpha);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = prev;
        }
    }
}
