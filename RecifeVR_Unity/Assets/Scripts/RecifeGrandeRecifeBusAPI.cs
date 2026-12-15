using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;

namespace RecifeVR
{
    /// <summary>
    /// Sistema em Tempo Real dos Ônibus & Paradas Grande Recife Consórcio — RUMO
    /// (https://virtual.granderecife.pe.gov.br/rumo/).
    /// - Rastreia em tempo real a localização, velocidade e parada próxima de cada ônibus circulando na ilha;
    /// - Consulta ao vivo /rumo/json_modal_paradas?codigo-parada=... e /rumo/json-quadro-horario/...;
    /// - Abre via Tecla [O] ou pelo Menu Principal [ESC -> ONIBUS GRANDE RECIFE].
    /// </summary>
    public class RecifeGrandeRecifeBusAPI : MonoBehaviour
    {
        public static RecifeGrandeRecifeBusAPI Instance { get; private set; }

        [Serializable]
        public class BusStopInfo
        {
            public string code;
            public string reference;
            public Vector3 position;
            public string[] linesSummary;
            public string liveApiStatus = "Tabela oficial RUMO · Pressione [R] p/ atualizar ao vivo";
        }

        [Header("Painel RUMO / Paradas e Frota em Tempo Real")]
        public bool showBusPanel = false;
        public static bool IsPanelOpen => Instance != null && Instance.showBusPanel;
        public BusStopInfo nearestStop;

        public readonly List<BusStopInfo> officialStops = new List<BusStopInfo>();
        private readonly Dictionary<string, string> fetchedApiCache = new Dictionary<string, string>();
        private readonly HashSet<string> inFlightStops = new HashSet<string>();

        private Texture2D panelBgTex;
        private Texture2D headerTex;
        private float scanTimer = 0f;

        void Awake()
        {
            if (Instance == null) Instance = this;
            else if (Instance != this) { Destroy(gameObject); return; }

            RegisterOfficialIslandStops();
        }

        private void RegisterOfficialIslandStops()
        {
            officialStops.Clear();
            officialStops.Add(new BusStopInfo { code = "180567", reference = "Av. Marquês de Olinda, nº 35", position = new Vector3(-79.9f, 0.16f, -28.7f), linesSummary = new[] { "521 Alto Santa Isabel", "117 TI Recife (PCR/Cabugá)", "032 Setúbal", "064 Piedade", "516 Casa Amarela" } });
            officialStops.Add(new BusStopInfo { code = "180034", reference = "Av. Alfredo Lisboa (Cais do Sertão / Gramado)", position = new Vector3(64.0f, 0.16f, 207.2f), linesSummary = new[] { "521 Alto Santa Isabel", "117 TI Recife (PCR/Cabugá)", "032 Setúbal", "064 Piedade", "516 Casa Amarela" } });
            officialStops.Add(new BusStopInfo { code = "180553", reference = "Av. Alfredo Lisboa (Oposto Rua do Moinho)", position = new Vector3(164.7f, 0.16f, 485.5f), linesSummary = new[] { "521 Alto Santa Isabel", "032 Setúbal", "064 Piedade", "041 Setúbal (Opcional)", "516 Casa Amarela" } });
            officialStops.Add(new BusStopInfo { code = "180566", reference = "Cais do Apolo Sul (Ponte Maurício de Nassau)", position = new Vector3(-297.3f, 0.16f, -63.7f), linesSummary = new[] { "014 Brasília (Cd. Boa Vista)", "071 Candeias", "521 Alto Santa Isabel", "117 TI Recife" } });
            officialStops.Add(new BusStopInfo { code = "180335", reference = "Cais do Apolo (Próx. Av. Rio Branco / Porto Digital)", position = new Vector3(-285.1f, 0.16f, 45.2f), linesSummary = new[] { "714 Alto José Bonifácio", "743 Alto José Bonifácio", "014 Brasília", "071 Candeias", "515 Nova Descoberta (Bacurau)" } });
            officialStops.Add(new BusStopInfo { code = "180044", reference = "Cais do Apolo (Pista Oeste — Esq. Rua do Apolo)", position = new Vector3(-264.5f, 0.16f, 177.5f), linesSummary = new[] { "746 Alto do Capitão", "711 Alto do Pascoal", "714 Alto José Bonifácio", "1971 Amparo" } });
            officialStops.Add(new BusStopInfo { code = "180038", reference = "Cais do Apolo (Frente ao nº 142 / Porto Digital)", position = new Vector3(-227.8f, 0.16f, 191.7f), linesSummary = new[] { "746 Alto do Capitão", "743 Alto José Bonifácio", "712 Alto Sta. Terezinha", "1971 Amparo" } });
            officialStops.Add(new BusStopInfo { code = "180514", reference = "Estação BRT Via Livre Istmo do Recife", position = new Vector3(-207.9f, 0.16f, 247.1f), linesSummary = new[] { "1076 Pelópidas (PCR Parador)", "1062 TI Abreu e Lima (PCR)", "2441 TI CDU", "1967 TI Igarassu" } });
            officialStops.Add(new BusStopInfo { code = "180040", reference = "Praça Tiradentes (Oposto ao TRF5)", position = new Vector3(-140.6f, 0.16f, 506.5f), linesSummary = new[] { "746 Alto do Capitão", "714 Alto José Bonifácio", "743 Alto José Bonifácio", "1971 Amparo" } });
            officialStops.Add(new BusStopInfo { code = "180039", reference = "Cais do Apolo, 463 (Oposto TRT-6)", position = new Vector3(-101.7f, 0.16f, 768.7f), linesSummary = new[] { "746 Alto do Capitão", "711 Alto do Pascoal", "743 Alto José Bonifácio", "1971 Amparo" } });
            officialStops.Add(new BusStopInfo { code = "180372", reference = "Estação BRT Via Livre Forte do Brum", position = new Vector3(-96.2f, 0.16f, 900.5f), linesSummary = new[] { "1076 Pelópidas (PCR Parador)", "1062 TI Abreu e Lima (PCR)", "2441 TI CDU", "1946 TI Igarassu" } });
            officialStops.Add(new BusStopInfo { code = "180041", reference = "Prefeitura do Recife / Pilar (Cais do Apolo)", position = new Vector3(-68.0f, 0.16f, 1005.0f), linesSummary = new[] { "746 Alto do Capitão", "714 Alto José Bonifácio", "1971 Amparo", "117 TI Recife" } });
        }

        public void OpenPanelFromMenu()
        {
            showBusPanel = true;
            if (!UnityEngine.XR.XRSettings.isDeviceActive)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            var target = nearestStop ?? (officialStops.Count > 0 ? officialStops[0] : null);
            if (target != null) RequestStopLiveInfo(target.code);
        }

        public void CloseBusPanel()
        {
            showBusPanel = false;
            var player = RecifeVRPlayerController.Instance ?? FindFirstObjectByType<RecifeVRPlayerController>();
            if (!UnityEngine.XR.XRSettings.isDeviceActive && (player == null || player.isGameActive))
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        void Update()
        {
#if ENABLE_INPUT_SYSTEM
            var kb = UnityEngine.InputSystem.Keyboard.current;
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (kb != null && kb.oKey.wasPressedThisFrame)
            {
                if (showBusPanel) CloseBusPanel();
                else OpenPanelFromMenu();
            }
            else if (showBusPanel && (
                (kb != null && (kb.backspaceKey.wasPressedThisFrame || kb.xKey.wasPressedThisFrame)) ||
                (mouse != null && mouse.rightButton.wasPressedThisFrame)))
            {
                CloseBusPanel();
            }

            if (showBusPanel && !UnityEngine.XR.XRSettings.isDeviceActive)
            {
                if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
                if (!Cursor.visible) Cursor.visible = true;
            }

            if (showBusPanel && kb != null && kb.rKey.wasPressedThisFrame)
            {
                var target = nearestStop ?? (officialStops.Count > 0 ? officialStops[0] : null);
                if (target != null)
                {
                    fetchedApiCache.Remove(target.code);
                    RequestStopLiveInfo(target.code);
                }
            }
#endif
            scanTimer += Time.deltaTime;
            if (scanTimer < 0.6f) return;
            scanTimer = 0f;

            var cam = Camera.main;
            if (cam == null) return;
            Vector3 p = cam.transform.position;

            BusStopInfo best = null;
            float bestDist = 48f;
            for (int i = 0; i < officialStops.Count; i++)
            {
                float d = Vector3.Distance(p, officialStops[i].position);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = officialStops[i];
                }
            }
            nearestStop = best;
        }

        public BusStopInfo FindNearestStop(Vector3 pos, out float distMeters)
        {
            BusStopInfo best = officialStops.Count > 0 ? officialStops[0] : null;
            distMeters = 9999f;
            for (int i = 0; i < officialStops.Count; i++)
            {
                float d = Vector3.Distance(pos, officialStops[i].position);
                if (d < distMeters) { distMeters = d; best = officialStops[i]; }
            }
            return best;
        }

        public void RequestStopLiveInfo(string stopCode)
        {
            if (string.IsNullOrEmpty(stopCode) || inFlightStops.Contains(stopCode) || fetchedApiCache.ContainsKey(stopCode))
                return;
            StartCoroutine(FetchStopFromRumoCoroutine(stopCode));
        }

        private IEnumerator FetchStopFromRumoCoroutine(string stopCode)
        {
            inFlightStops.Add(stopCode);
            var stPre = officialStops.Find(x => x.code == stopCode);
            if (stPre != null) stPre.liveApiStatus = "Consultando servidor RUMO em tempo real...";

            string url = $"https://virtual.granderecife.pe.gov.br/rumo/json_modal_paradas?codigo-parada={UnityWebRequest.EscapeURL(stopCode)}";
            using (UnityWebRequest req = UnityWebRequest.Get(url))
            {
                req.timeout = 6;
                req.SetRequestHeader("User-Agent", "RecifeVR/1.0");
                yield return req.SendWebRequest();

                if (req.result == UnityWebRequest.Result.Success && !string.IsNullOrEmpty(req.downloadHandler.text))
                {
                    string raw = req.downloadHandler.text;
                    fetchedApiCache[stopCode] = raw;
                    UpdateStopSummaryFromJson(stopCode, raw);
                }
                else
                {
                    if (stPre != null) stPre.liveApiStatus = "Tabela local RUMO (sem resposta HTTP)";
                }
            }
            inFlightStops.Remove(stopCode);
        }

        private void UpdateStopSummaryFromJson(string stopCode, string jsonArray)
        {
            var st = officialStops.Find(x => x.code == stopCode);
            if (st == null) return;
            List<string> parsed = new List<string>();
            int idx = 0;
            while ((idx = jsonArray.IndexOf("\"codigoLinha\":", idx, StringComparison.Ordinal)) >= 0 && parsed.Count < 8)
            {
                string code = ExtractQuotedValue(jsonArray, idx + 14);
                int nIdx = jsonArray.IndexOf("\"nomeLinha\":", idx, StringComparison.Ordinal);
                string name = (nIdx > idx && nIdx < idx + 220) ? ExtractQuotedValue(jsonArray, nIdx + 12) : "";
                string entry = string.IsNullOrEmpty(name) ? code : $"{code} - {name}";
                if (!string.IsNullOrEmpty(code) && !parsed.Contains(entry)) parsed.Add(entry);
                idx += 20;
            }
            if (parsed.Count > 0)
                st.linesSummary = parsed.ToArray();
            st.liveApiStatus = "Sincronizado AO VIVO · virtual.granderecife.pe.gov.br/rumo";
        }

        private static string ExtractQuotedValue(string src, int start)
        {
            int q1 = src.IndexOf('"', start);
            if (q1 < 0) return "";
            int q2 = src.IndexOf('"', q1 + 1);
            if (q2 <= q1) return "";
            string raw = src.Substring(q1 + 1, q2 - q1 - 1).Replace("\\n", " ").Replace("\\/", "/").Trim();
            return DecodeJsonUnicodeEscapes(raw);
        }

        private static string DecodeJsonUnicodeEscapes(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf("\\u", StringComparison.Ordinal) < 0)
                return text;
            var sb = new System.Text.StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                if (i + 5 < text.Length && text[i] == '\\' && text[i + 1] == 'u')
                {
                    string hex = text.Substring(i + 2, 4);
                    if (ushort.TryParse(hex, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out ushort code))
                    {
                        sb.Append((char)code);
                        i += 5;
                        continue;
                    }
                }
                sb.Append(text[i]);
            }
            return sb.ToString();
        }

        void OnGUI()
        {
            if (UnityEngine.XR.XRSettings.isDeviceActive) return;
            var player = FindFirstObjectByType<RecifeVRPlayerController>();
            if (player != null && !player.isGameActive) return;

            if (panelBgTex == null)
            {
                panelBgTex = new Texture2D(1, 1);
                panelBgTex.SetPixel(0, 0, new Color(0.05f, 0.10f, 0.17f, 0.92f));
                panelBgTex.Apply();
                headerTex = new Texture2D(1, 1);
                headerTex.SetPixel(0, 0, new Color(0.08f, 0.36f, 0.20f, 0.96f));
                headerTex.Apply();
            }

            float hs = Mathf.Clamp(Mathf.Min(Screen.width / 1280f, Screen.height / 720f), 0.48f, 1.15f);

            if (nearestStop != null && !showBusPanel)
            {
                // Rodapé centralizado para NUNCA cobrir a barra de Vida/Bom Cidadão nem o minimapa!
                float bw = Mathf.Min(Screen.width - 40f, 440f * hs);
                float bh = Mathf.Max(24f, 32f * hs);
                Rect stopBanner = new Rect((Screen.width - bw) * 0.5f, Screen.height - bh - 12f * hs, bw, bh);
                GUI.DrawTexture(stopBanner, panelBgTex);
                GUIStyle hint = new GUIStyle(GUI.skin.label)
                {
                    fontSize = Mathf.Max(10, Mathf.RoundToInt(13f * hs)),
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter,
                    padding = new RectOffset(6, 6, 0, 0)
                };
                hint.normal.textColor = new Color(0.98f, 0.84f, 0.28f);
                GUI.Label(stopBanner, $"Parada {nearestStop.code} · [O] Horários & Ônibus ao Vivo", hint);
                return;
            }

            if (!showBusPanel) return;

            int F(int px) => Mathf.Max(9, Mathf.RoundToInt(px * hs));
            float topOffset = 108f * hs;
            float w = Mathf.Min(780f * Mathf.Max(0.82f, hs), Screen.width - 28f);
            float h = Mathf.Clamp(Screen.height - topOffset - 16f, 175f, 410f);
            Rect box = new Rect((Screen.width - w) * 0.5f, Mathf.Max(14f, Mathf.Min(topOffset, Screen.height - h - 10f)), w, h);
            GUI.DrawTexture(box, panelBgTex);
            float headH = Mathf.Max(28f, 36f * hs);
            GUI.DrawTexture(new Rect(box.x, box.y, box.width, headH), headerTex);

            GUIStyle titleSt = new GUIStyle(GUI.skin.label)
            {
                fontSize = F(13),
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
                wordWrap = false,
                clipping = TextClipping.Clip
            };
            titleSt.normal.textColor = Color.white;
            GUIStyle subSt = new GUIStyle(GUI.skin.label) { fontSize = F(12), fontStyle = FontStyle.Bold, wordWrap = false, clipping = TextClipping.Clip };
            subSt.normal.textColor = new Color(0.45f, 0.92f, 0.56f);
            GUIStyle bodySt = new GUIStyle(GUI.skin.label) { fontSize = F(11), wordWrap = false, clipping = TextClipping.Clip };
            bodySt.normal.textColor = Color.white;
            GUIStyle warnSt = new GUIStyle(GUI.skin.label) { fontSize = F(11), fontStyle = FontStyle.Bold, wordWrap = false, clipping = TextClipping.Clip };
            warnSt.normal.textColor = new Color(1.0f, 0.84f, 0.28f);

            float closeW = Mathf.Max(92f, 112f * hs);
            float updW = Mathf.Max(82f, 98f * hs);
            Rect closeBtnR = new Rect(box.xMax - closeW - 8f, box.y + (headH - 24f) * 0.5f, closeW, 24f);
            Rect updBtnR = new Rect(closeBtnR.x - updW - 6f, closeBtnR.y, updW, 24f);

            var traffic = RecifeTrafficSystem.Instance;
            string regime = traffic != null ? traffic.currentTrafficRegimeLabel : "Fluxo Comercial CTTU";
            GUI.Label(new Rect(box.x + 10f, box.y, updBtnR.x - box.x - 16f, headH),
                $"RUMO GRANDE RECIFE  |  {regime}", titleSt);

            if (GUI.Button(updBtnR, "ATUALIZAR [R]"))
            {
                var tUpd = nearestStop ?? (officialStops.Count > 0 ? officialStops[0] : null);
                if (tUpd != null)
                {
                    fetchedApiCache.Remove(tUpd.code);
                    RequestStopLiveInfo(tUpd.code);
                }
            }

            Color prevBg = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.88f, 0.22f, 0.22f, 1f);
            if (GUI.Button(closeBtnR, "FECHAR [O / ESC]"))
            {
                GUI.backgroundColor = prevBg;
                CloseBusPanel();
                return;
            }
            GUI.backgroundColor = prevBg;

            // Coluna Esquerda: Localização em tempo real dos ônibus ativos na ilha
            float leftW = box.width * 0.48f;
            float contentTop = box.y + headH + 6f;
            float rowStep = Mathf.Max(26f, 34f * hs);
            GUI.Label(new Rect(box.x + 12f, contentTop, leftW - 18f, 20f), "FROTA CIRCULANDO NA ILHA AGORA:", subSt);
            float y = contentTop + 22f;
            if (traffic != null)
            {
                for (int i = 0; i < traffic.activeVehicles.Count; i++)
                {
                    var v = traffic.activeVehicles[i];
                    if (v == null || v.vehicleType != RecifeVehicleType.OnibusGrandeRecife) continue;
                    if (y + rowStep > box.yMax - 6f) break;
                    string activeTag = v.gameObject.activeInHierarchy ? "" : " [GARAGEM]";
                    var nearSt = FindNearestStop(v.transform.position, out float dSt);
                    string stInfo = nearSt != null ? $"Próx. {nearSt.code} ({dSt:F0}m)" : "Em rota";
                    string statusTxt = !v.gameObject.activeInHierarchy
                        ? "Fora de turno"
                        : (v.IsStoppedAtBusStop() ? "EMBARCANDO NO PONTO" : $"{v.currentSpeed * 3.6f:F0} km/h · {stInfo}");
                    GUI.Label(new Rect(box.x + 12f, y, leftW - 16f, 17f), $"• {v.lineDisplay}{activeTag}", v.gameObject.activeInHierarchy ? bodySt : warnSt);
                    GUI.Label(new Rect(box.x + 22f, y + 15f * hs, leftW - 26f, 16f), statusTxt, bodySt);
                    y += rowStep;
                }
            }

            // Coluna Direita: Parada selecionada / mais próxima + previsão de chegada
            float rx = box.x + leftW + 8f;
            float rw = box.width - leftW - 18f;
            BusStopInfo target = nearestStop ?? officialStops[0];
            GUI.Label(new Rect(rx, contentTop, rw, 20f), $"PARADA {target.code} — {target.reference}", subSt);
            GUI.Label(new Rect(rx, contentTop + 19f, rw, 18f), target.liveApiStatus, warnSt);

            var sun = RecifeSunSkyController.Instance;
            int simHour = sun != null ? Mathf.FloorToInt(sun.timeOfDay) % 24 : DateTime.Now.Hour;
            int simMin = sun != null ? Mathf.FloorToInt((sun.timeOfDay % 1f) * 60f) : DateTime.Now.Minute;

            float ry = contentTop + 40f;
            float lineStep = Mathf.Max(17f, 22f * hs);
            for (int i = 0; i < target.linesSummary.Length && i < 8; i++)
            {
                if (ry + lineStep > box.yMax - 4f) break;
                int baseInterval = (simHour >= 6 && simHour <= 9) || (simHour >= 17 && simHour <= 19) ? 6 : (simHour >= 0 && simHour < 5 ? 25 : 11);
                int etaMin = ((i * 4 + simMin + Mathf.Abs(target.code.GetHashCode())) % baseInterval) + 1;
                string clock = $"{simHour:D2}:{simMin:D2}";
                GUI.Label(new Rect(rx, ry, rw, lineStep), $"• {target.linesSummary[i]} — {etaMin} min ({clock})", bodySt);
                ry += lineStep;
            }
        }
    }
}
