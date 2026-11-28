using UnityEngine;
using System.Collections.Generic;

namespace RecifeVR
{
    public enum RecifeVehicleType
    {
        OnibusGrandeRecife = 0,
        CarroSedan = 1,
        CarroTaxiRecife = 2,
        Moto160cc = 3
    }

    /// <summary>
    /// Veículo autônomo do trânsito do Recife com Física Completa de Colisão / Batida de Carro:
    /// - Reage a batidas do carro do jogador, outros veículos e tiros da pistolinha da capivara;
    /// - Derrapa com impulso físico, gira, inclina a suspensão (motos tombam de lado!), buzina, pisca-alerta e solta fumaça;
    /// - Se um carro desgovernado deslizar sobre pedestres ou ciclistas, aciona o atropelamento / queda de bicicleta!
    /// </summary>
    public class RecifeVehicle : MonoBehaviour
    {
        [Header("Tipo e Características")]
        public RecifeVehicleType vehicleType = RecifeVehicleType.CarroSedan;
        public string lineDisplay = "";
        public float cruisingSpeed = 10.5f;
        public float currentSpeed = 0f;
        public float acceleration = 4.2f;
        public float brakingDeceleration = 9.5f;
        public float stopDistance = 6.0f;
        public float turnSpeed = 85.0f;

        [Header("Rota e Waypoints Globais")]
        public List<Vector3> waypoints = new List<Vector3>();
        public int currentWaypointIndex = 0;
        public bool loopRoute = true;

        [Header("Elementos Visuais e Iluminação")]
        public Renderer[] brakeLightRenderers;
        public GameObject[] headlightObjects;
        public Transform[] wheelTransforms;
        public float wheelRadius = 0.35f;

        // Estado de Colisão / Batida Física
        public bool isCrashedOrStalled => crashRecoveryTimer > 0f;
        public bool IsStoppedAtBusStop() => busStopDwellTimer > 0f;
        private float baseCruisingSpeed = 10.5f;
        private float dynamicSpeedScale = 1.0f;
        private Vector3 crashSlideVelocity = Vector3.zero;
        private float crashSpinAngularVel = 0f;
        private float crashRecoveryTimer = 0f;
        private float crashRollAngle = 0f;
        private float crashPitchJolt = 0f;
        private int bulletDamageCount = 0;
        private GameObject smokePuffObj;

        private Color brakeOffColor = new Color(0.40f, 0.05f, 0.05f);
        private Color brakeOnColor = new Color(1.0f, 0.10f, 0.05f);
        private Color hazardAmberColor = new Color(1.0f, 0.62f, 0.05f);
        private bool isBraking = false;
        private float raycastLength = 14.0f;
        private GameObject headlightBeamQuad;
        private float busStopDwellTimer = 0f;
        private float busStopCooldownTimer = 0f;

        private static AudioClip sharedCrashClip;
        private static AudioClip sharedHornClip;

        void Start()
        {
            if (vehicleType == RecifeVehicleType.OnibusGrandeRecife)
            {
                cruisingSpeed = 8.5f;
                stopDistance = 9.0f;
                wheelRadius = 0.52f;
                raycastLength = 18.0f;
            }
            else if (vehicleType == RecifeVehicleType.Moto160cc)
            {
                cruisingSpeed = 11.5f;
                stopDistance = 4.2f;
                wheelRadius = 0.32f;
                raycastLength = 12.0f;
            }

            currentSpeed = cruisingSpeed * 0.8f;
            baseCruisingSpeed = cruisingSpeed;
            EnsureCrashAudioClips();
        }

        public void SetTrafficTimeScale(float scale)
        {
            dynamicSpeedScale = Mathf.Clamp(scale, 0.45f, 1.15f);
            if (baseCruisingSpeed > 0f) cruisingSpeed = baseCruisingSpeed * dynamicSpeedScale;
        }

        private static void EnsureCrashAudioClips()
        {
            if (sharedCrashClip != null) return;
            int sr = 22050;

            // Som metálico de batida de carro + derrapada de pneu
            int nc = Mathf.CeilToInt(sr * 0.55f);
            float[] cdata = new float[nc];
            System.Random rng = new System.Random(2026);
            float lp = 0f, ph = 0f;
            for (int i = 0; i < nc; i++)
            {
                float t = i / (float)nc;
                float env = Mathf.Exp(-t * 6.5f);
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp += (noise - lp) * Mathf.Lerp(0.45f, 0.08f, t);
                ph += 2f * Mathf.PI * Mathf.Lerp(145f, 48f, t) / sr;
                float screech = Mathf.Sin(i * 0.42f) * Mathf.Exp(-t * 9f) * 0.25f;
                cdata[i] = Mathf.Clamp((lp * 0.90f + Mathf.Sin(ph) * 0.65f + screech) * env, -1f, 1f);
            }
            sharedCrashClip = AudioClip.Create("Car_Crash_Crunch", nc, 1, sr, false);
            sharedCrashClip.SetData(cdata, 0);

            // Buzina dupla de susto no trânsito
            int nh = Mathf.CeilToInt(sr * 0.42f);
            float[] hdata = new float[nh];
            float p1 = 0f, p2 = 0f;
            for (int i = 0; i < nh; i++)
            {
                float t = i / (float)nh;
                float gate = (t < 0.42f || t > 0.54f) ? 1f : 0f;
                p1 += 2f * Mathf.PI * 415f / sr;
                p2 += 2f * Mathf.PI * 520f / sr;
                hdata[i] = (Mathf.Sin(p1) * 0.45f + Mathf.Sin(p2) * 0.45f) * gate * (1f - t * 0.35f) * 0.55f;
            }
            sharedHornClip = AudioClip.Create("Car_Horn_Honk", nh, 1, sr, false);
            sharedHornClip.SetData(hdata, 0);
        }

        public static void PlayCrashSoundAt(Vector3 pos, float volume = 0.85f, bool withHorn = true)
        {
            EnsureCrashAudioClips();
            if (sharedCrashClip != null) AudioSource.PlayClipAtPoint(sharedCrashClip, pos, volume);
            if (withHorn && sharedHornClip != null) AudioSource.PlayClipAtPoint(sharedHornClip, pos, volume * 0.65f);
        }

        /// <summary>
        /// Aplica impacto físico de batida de carro ou disparo de arma.
        /// </summary>
        public void ApplyCollisionOrBulletImpact(Vector3 hitPoint, Vector3 impulseVelocity, bool isBullet = false)
        {
            EnsureCrashAudioClips();

            float massResistance = (vehicleType == RecifeVehicleType.OnibusGrandeRecife) ? 0.32f
                                 : (vehicleType == RecifeVehicleType.Moto160cc ? 1.45f : 0.85f);

            if (isBullet)
            {
                bulletDamageCount++;
                crashPitchJolt = Random.Range(-5f, 5f);
                if (sharedHornClip != null && bulletDamageCount == 1)
                    AudioSource.PlayClipAtPoint(sharedHornClip, transform.position, 0.65f);

                // Moto tomba no 1º tiro; carro para/derrapa após 2 tiros!
                if (vehicleType != RecifeVehicleType.Moto160cc && bulletDamageCount < 2)
                {
                    currentSpeed = Mathf.Min(currentSpeed * 1.35f + 3f, cruisingSpeed * 1.6f); // Acelera assustado no 1º tiro!
                    return;
                }
            }
            else
            {
                PlayCrashSoundAt(hitPoint, 0.88f, vehicleType != RecifeVehicleType.Moto160cc);
                if (RecifeCapybaraPistol.Instance != null)
                    RecifeCapybaraPistol.Instance.SpawnSparkBurst(hitPoint, Vector3.up, 14, 1.45f);
            }

            Vector3 flatImpulse = impulseVelocity;
            flatImpulse.y = 0f;
            crashSlideVelocity += flatImpulse * massResistance;
            if (crashSlideVelocity.magnitude > 16f)
                crashSlideVelocity = crashSlideVelocity.normalized * 16f;

            // Calcula torque de giro conforme o ponto de batida (frente x traseira)
            Vector3 localHit = transform.InverseTransformPoint(hitPoint);
            crashSpinAngularVel = Mathf.Clamp((localHit.z >= 0f ? 1f : -1f) * Random.Range(95f, 195f) * massResistance * (Random.value > 0.5f ? 1f : -1f), -240f, 240f);
            crashPitchJolt = -9.5f * massResistance;
            crashRecoveryTimer = (vehicleType == RecifeVehicleType.Moto160cc) ? 5.5f : 4.2f;
            currentSpeed = 0f;

            // Se for motocicleta, tomba lateralmente no asfalto!
            if (vehicleType == RecifeVehicleType.Moto160cc)
            {
                crashRollAngle = (Random.value > 0.5f ? 80f : -80f);
            }
            else
            {
                crashRollAngle = Random.Range(-8f, 8f);
            }

            EnsureSmokeVisual();
            if (smokePuffObj != null) smokePuffObj.SetActive(true);
        }

        private void EnsureSmokeVisual()
        {
            if (smokePuffObj != null) return;
            Shader s = RecifeShaderHelper.GetTransparentShader();
            smokePuffObj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            smokePuffObj.name = "Fumaca_Batida_Capo";
            smokePuffObj.transform.SetParent(transform, false);
            float zFront = (vehicleType == RecifeVehicleType.OnibusGrandeRecife) ? 5.4f : (vehicleType == RecifeVehicleType.Moto160cc ? 0.3f : 1.9f);
            smokePuffObj.transform.localPosition = new Vector3(0f, 0.85f, zFront);
            smokePuffObj.transform.localScale = new Vector3(0.75f, 0.65f, 0.75f);
            Destroy(smokePuffObj.GetComponent<Collider>());
            smokePuffObj.GetComponent<Renderer>().sharedMaterial = new Material(s) { color = new Color(0.25f, 0.25f, 0.27f, 0.58f) };
            smokePuffObj.SetActive(false);
        }

        void Update()
        {
            float dt = Time.deltaTime;

            // =========================================================================
            // MODO PÓS-BATIDA / DERRAPADA FÍSICA + PISCA-ALERTA + FUGA/RECUPERAÇÃO
            // =========================================================================
            if (crashRecoveryTimer > 0f)
            {
                crashRecoveryTimer -= dt;

                // Desliza com atrito de pneu no asfalto
                if (crashSlideVelocity.sqrMagnitude > 0.02f)
                {
                    Vector3 nextP = transform.position + crashSlideVelocity * dt;
                    nextP.y = 0.18f;
                    transform.position = nextP;
                    crashSlideVelocity = Vector3.MoveTowards(crashSlideVelocity, Vector3.zero, 11.5f * dt);

                    // Carro desgovernado pode bater em outro veículo ou atropelar pedestres/ciclistas!
                    if (crashSlideVelocity.magnitude > 2.2f)
                    {
                        if (RecifeCityLifeSystem.Instance != null)
                            RecifeCityLifeSystem.Instance.CheckVehicleRunOver(transform.position, crashSlideVelocity, 2.3f);

                        if (RecifeTrafficSystem.Instance != null)
                        {
                            var fleet = RecifeTrafficSystem.Instance.activeVehicles;
                            for (int i = 0; i < fleet.Count; i++)
                            {
                                var ov = fleet[i];
                                if (ov == null || ov == this || ov.isCrashedOrStalled) continue;
                                if (Vector3.Distance(transform.position, ov.transform.position) < 3.4f)
                                {
                                    ov.ApplyCollisionOrBulletImpact((transform.position + ov.transform.position) * 0.5f, crashSlideVelocity * 0.7f, false);
                                    crashSlideVelocity *= -0.35f;
                                }
                            }
                        }
                    }
                }

                // Giro de derrapagem + inclinação de batida
                if (Mathf.Abs(crashSpinAngularVel) > 0.5f)
                {
                    transform.Rotate(0f, crashSpinAngularVel * dt, 0f, Space.World);
                    crashSpinAngularVel = Mathf.MoveTowards(crashSpinAngularVel, 0f, 180f * dt);
                }

                crashPitchJolt = Mathf.Lerp(crashPitchJolt, 0f, dt * 5f);
                float targetRoll = (crashRecoveryTimer < 0.8f) ? 0f : crashRollAngle;
                float curYaw = transform.eulerAngles.y;
                float curRoll = Mathf.LerpAngle(transform.eulerAngles.z, targetRoll, dt * 6f);
                transform.rotation = Quaternion.Euler(crashPitchJolt, curYaw, curRoll);

                // Pisca-alerta laranja intermitente + fumaça subindo
                bool blink = Mathf.FloorToInt(Time.time * 5f) % 2 == 0;
                ApplyTailLightColor(blink ? hazardAmberColor : brakeOffColor);
                if (smokePuffObj != null)
                {
                    float pulse = 0.65f + 0.25f * Mathf.Sin(Time.time * 7f);
                    smokePuffObj.transform.localScale = new Vector3(pulse, pulse * 0.9f, pulse);
                    if (crashRecoveryTimer <= 0.05f) smokePuffObj.SetActive(false);
                }

                if (crashRecoveryTimer <= 0f)
                {
                    bulletDamageCount = 0;
                    crashRollAngle = 0f;
                    transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
                }
                UpdateHeadlights();
                return;
            }

            if (waypoints == null || waypoints.Count == 0) return;

            // Atropelamento caso um pedestre/ciclista entre exatamente na frente do veículo em movimento!
            if (currentSpeed > 3.0f && RecifeCityLifeSystem.Instance != null)
            {
                float frontOffset = (vehicleType == RecifeVehicleType.OnibusGrandeRecife) ? 5.6f : 2.1f;
                float hitRadius = (vehicleType == RecifeVehicleType.OnibusGrandeRecife) ? 1.55f : 1.15f;
                RecifeCityLifeSystem.Instance.CheckVehicleRunOver(transform.position + transform.forward * frontOffset, transform.forward * currentSpeed, hitRadius);
            }

            // 1. Verificação Anti-Colisão Frontal + Parada em Pontos Oficiais Grande Recife (apenas ônibus!)
            if (busStopCooldownTimer > 0f) busStopCooldownTimer -= dt;
            if (vehicleType == RecifeVehicleType.OnibusGrandeRecife && busStopDwellTimer <= 0f && busStopCooldownTimer <= 0f && RecifeGrandeRecifeBusAPI.Instance != null)
            {
                var stops = RecifeGrandeRecifeBusAPI.Instance.officialStops;
                for (int si = 0; si < stops.Count; si++)
                {
                    if (Vector2.Distance(new Vector2(transform.position.x, transform.position.z), new Vector2(stops[si].position.x, stops[si].position.z)) < 11.5f)
                    {
                        busStopDwellTimer = 2.2f;
                        busStopCooldownTimer = 14.0f;
                        break;
                    }
                }
            }

            bool vehicleAhead = CheckVehicleAhead(out float distanceToObstacle);

            float targetSpeed = cruisingSpeed;
            if (busStopDwellTimer > 0f)
            {
                busStopDwellTimer -= dt;
                targetSpeed = 0f;
            }
            else if (vehicleAhead)
            {
                if (distanceToObstacle <= stopDistance)
                    targetSpeed = 0f;
                else
                    targetSpeed = cruisingSpeed * Mathf.Clamp01((distanceToObstacle - stopDistance) / (raycastLength - stopDistance));
            }

            if (currentSpeed > targetSpeed)
            {
                currentSpeed = Mathf.MoveTowards(currentSpeed, targetSpeed, brakingDeceleration * dt);
                SetBrakingLights(true);
            }
            else
            {
                currentSpeed = Mathf.MoveTowards(currentSpeed, targetSpeed, acceleration * dt);
                SetBrakingLights(false);
            }

            Vector3 targetPoint = waypoints[currentWaypointIndex];
            Vector3 toTarget = targetPoint - transform.position;
            toTarget.y = 0f;

            if (toTarget.sqrMagnitude < 5.0f)
            {
                currentWaypointIndex++;
                if (currentWaypointIndex >= waypoints.Count)
                    currentWaypointIndex = loopRoute ? 0 : waypoints.Count - 1;
                targetPoint = waypoints[currentWaypointIndex];
                toTarget = targetPoint - transform.position;
                toTarget.y = 0f;
            }

            if (toTarget.sqrMagnitude > 0.05f)
            {
                Quaternion desiredRot = Quaternion.LookRotation(toTarget.normalized, Vector3.up);
                transform.rotation = Quaternion.RotateTowards(transform.rotation, desiredRot, turnSpeed * dt);
            }

            Vector3 nextPos = transform.position + transform.forward * (currentSpeed * dt);
            nextPos.y = 0.18f;
            transform.position = nextPos;

            if (wheelTransforms != null)
            {
                float rotAngle = (currentSpeed * dt / (2f * Mathf.PI * wheelRadius)) * 360f;
                for (int w = 0; w < wheelTransforms.Length; w++)
                {
                    if (wheelTransforms[w] != null)
                        wheelTransforms[w].Rotate(Vector3.right, rotAngle, Space.Self);
                }
            }

            UpdateHeadlights();
        }

        private bool CheckVehicleAhead(out float distance)
        {
            distance = 999f;
            float checkDist = Mathf.Min(stopDistance + currentSpeed * 0.85f, raycastLength);

            Vector3 rayOrigin = transform.position + Vector3.up * 0.7f + transform.forward * 1.0f;
            if (Physics.SphereCast(rayOrigin, 0.85f, transform.forward, out RaycastHit hit, checkDist))
            {
                if (hit.collider != null && hit.collider.gameObject != gameObject)
                {
                    var otherVeh = hit.collider.GetComponentInParent<RecifeVehicle>();
                    if (otherVeh != null && otherVeh != this)
                    {
                        distance = hit.distance;
                        return true;
                    }
                }
            }

            if (RecifeTrafficSystem.Instance != null)
            {
                var others = RecifeTrafficSystem.Instance.activeVehicles;
                for (int i = 0; i < others.Count; i++)
                {
                    var other = others[i];
                    if (other == null || other == this) continue;

                    Vector3 diff = other.transform.position - transform.position;
                    float forwardDist = Vector3.Dot(diff, transform.forward);
                    float lateralDist = Mathf.Abs(Vector3.Dot(diff, transform.right));

                    if (forwardDist > 0.1f && forwardDist < checkDist && lateralDist < 2.2f && forwardDist < distance)
                    {
                        distance = forwardDist;
                        return true;
                    }
                }
            }

            return false;
        }

        private void SetBrakingLights(bool braking)
        {
            if (isBraking == braking) return;
            isBraking = braking;
            ApplyTailLightColor(isBraking ? brakeOnColor : brakeOffColor);
        }

        private void ApplyTailLightColor(Color c)
        {
            if (brakeLightRenderers == null) return;
            for (int i = 0; i < brakeLightRenderers.Length; i++)
            {
                if (brakeLightRenderers[i] != null)
                    brakeLightRenderers[i].material.color = c;
            }
        }

        private void EnsureHeadlightBeam()
        {
            if (headlightBeamQuad != null) return;
            headlightBeamQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            headlightBeamQuad.name = "Farol_Feixe_Asfalto";
            headlightBeamQuad.transform.SetParent(transform, false);
            float zFwd = vehicleType == RecifeVehicleType.OnibusGrandeRecife ? 9.5f : (vehicleType == RecifeVehicleType.Moto160cc ? 4.2f : 5.8f);
            float w = vehicleType == RecifeVehicleType.Moto160cc ? 2.2f : 4.2f;
            float len = vehicleType == RecifeVehicleType.Moto160cc ? 6.5f : 10.5f;
            headlightBeamQuad.transform.localPosition = new Vector3(0f, 0.08f, zFwd);
            headlightBeamQuad.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            headlightBeamQuad.transform.localScale = new Vector3(w, len, 1f);
            Destroy(headlightBeamQuad.GetComponent<Collider>());

            Shader s = RecifeShaderHelper.GetTransparentShader();
            Material m = new Material(s) { color = new Color(1.0f, 0.96f, 0.78f, 0.24f) };
            headlightBeamQuad.GetComponent<Renderer>().sharedMaterial = m;
            headlightBeamQuad.SetActive(false);
        }

        private void UpdateHeadlights()
        {
            EnsureHeadlightBeam();
            bool lightsOn = (RecifeNightLightingController.Instance != null && RecifeNightLightingController.Instance.ComputeNightFactor() > 0.5f)
                         || (RecifeSunSkyController.Instance != null && RecifeSunSkyController.Instance.IsNight());

            if (headlightBeamQuad != null && headlightBeamQuad.activeSelf != lightsOn)
                headlightBeamQuad.SetActive(lightsOn);

            if (headlightObjects == null) return;
            for (int i = 0; i < headlightObjects.Length; i++)
            {
                if (headlightObjects[i] != null && headlightObjects[i].activeSelf != lightsOn)
                    headlightObjects[i].SetActive(lightsOn);
            }
        }
    }
}
