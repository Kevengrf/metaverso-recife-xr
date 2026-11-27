using UnityEngine;
using System;
using System.IO;
using System.Text;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Globalization;
using System.Collections.Generic;

namespace RecifeVR
{
    /// <summary>
    /// Importador de Modelos 3D (.OBJ + Texturas .PNG/.JPG) em Tempo Real para Meta Quest 3S e Desktop.
    /// - Parser nativo em C# (100% compatível com IL2CPP ARM64 do Quest, sem dependências externas).
    /// - Escaneia automaticamente pastas locais (/sdcard/Download/RecifeVR_Models e persistentDataPath/ImportedModels).
    /// - Mini Servidor Web HTTP na porta 8088: permite subir arquivos .obj/.png/.jpg direto do navegador do PC/celular
    ///   para dentro do óculos Quest na mesma rede Wi-Fi e spawnar na frente do jogador!
    /// </summary>
    public class RecifeRuntimeObjImporter : MonoBehaviour
    {
        public static RecifeRuntimeObjImporter Instance { get; private set; }

        [Header("Servidor de Upload 3D (Wi-Fi)")]
        public int uploadServerPort = 8088;
        public bool isServerRunning { get; private set; }
        public string localIpAddress { get; private set; } = "127.0.0.1";
        public string lastStatusMessage { get; private set; } = "Pronto para importar .OBJ";

        public string PrimaryModelsFolder => Path.Combine(Application.persistentDataPath, "ImportedModels");
        public string ExternalModelsFolder
        {
            get
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                return "/sdcard/Download/RecifeVR_Models";
#else
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "metaverso", "ImportedModels");
#endif
            }
        }

        private TcpListener tcpListener;
        private Thread serverThread;
        private volatile bool stopServerFlag = false;

        // Fila thread-safe para spawnar modelos recebidos pelo servidor HTTP na thread principal do Unity
        private readonly Queue<string> pendingSpawnQueue = new Queue<string>();
        private readonly object queueLock = new object();

        public event Action<GameObject> OnModelImported;

        void Awake()
        {
            if (Instance == null) Instance = this;
            else if (Instance != this) { Destroy(gameObject); return; }

            EnsureFoldersAndSampleModel();
            localIpAddress = GetLocalIPAddress();
        }

        void Update()
        {
            string fileToSpawn = null;
            lock (queueLock)
            {
                if (pendingSpawnQueue.Count > 0)
                    fileToSpawn = pendingSpawnQueue.Dequeue();
            }

            if (!string.IsNullOrEmpty(fileToSpawn) && File.Exists(fileToSpawn))
            {
                Transform cam = Camera.main != null ? Camera.main.transform : transform;
                Vector3 spawnPos = cam.position + cam.forward * 5.0f;
                spawnPos.y = Mathf.Max(0.2f, spawnPos.y - 0.8f);
                GameObject spawned = ImportObjFile(fileToSpawn, spawnPos);
                if (spawned != null)
                {
                    lastStatusMessage = $"Importado via Web: {Path.GetFileName(fileToSpawn)}";
                    OnModelImported?.Invoke(spawned);
                }
            }
        }

        void OnDestroy()
        {
            StopUploadServer();
        }

        private void EnsureFoldersAndSampleModel()
        {
            try
            {
                Directory.CreateDirectory(PrimaryModelsFolder);
                string samplePath = Path.Combine(PrimaryModelsFolder, "Exemplo_Obelisco_Recife.obj");
                if (!File.Exists(samplePath))
                {
                    File.WriteAllText(samplePath, GenerateSampleObeliskObj());
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[RecifeObjImporter] Aviso ao criar pasta primária: {e.Message}");
            }

            try
            {
                if (!Directory.Exists(ExternalModelsFolder))
                    Directory.CreateDirectory(ExternalModelsFolder);
            }
            catch
            {
                // Sem permissão de escrita externa em alguns ambientes; usa PrimaryModelsFolder normalmente
            }
        }

        public List<string> GetAvailableObjFiles()
        {
            List<string> files = new List<string>();
            TryCollectObj(PrimaryModelsFolder, files);
            TryCollectObj(ExternalModelsFolder, files);
            return files;
        }

        private void TryCollectObj(string dir, List<string> target)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
                string[] found = Directory.GetFiles(dir, "*.obj", SearchOption.TopDirectoryOnly);
                foreach (var f in found)
                {
                    if (!target.Contains(f)) target.Add(f);
                }
            }
            catch { }
        }

        /// <summary>
        /// Carrega um arquivo .OBJ do disco e cria um GameObject 3D completo com Mesh, Collider e Textura (se houver).
        /// </summary>
        public GameObject ImportObjFile(string filePath, Vector3 spawnPosition)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                lastStatusMessage = "Arquivo .OBJ não encontrado.";
                return null;
            }

            try
            {
                Mesh mesh = ParseObjToMesh(filePath);
                if (mesh == null || mesh.vertexCount == 0)
                {
                    lastStatusMessage = "Erro: malha .OBJ vazia ou inválida.";
                    return null;
                }

                string modelName = Path.GetFileNameWithoutExtension(filePath);
                GameObject root = new GameObject($"Imported3D_{modelName}");
                root.transform.position = spawnPosition;
                root.transform.rotation = Quaternion.identity;

                MeshFilter mf = root.AddComponent<MeshFilter>();
                mf.sharedMesh = mesh;

                MeshRenderer mr = root.AddComponent<MeshRenderer>();
                Shader s = Shader.Find("Standard") ?? Shader.Find("Universal Render Pipeline/Lit");
                Material mat = new Material(s);
                mat.color = new Color(0.92f, 0.90f, 0.86f);
                if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.35f);

                // Procura textura .png ou .jpg com o mesmo nome na mesma pasta
                string dir = Path.GetDirectoryName(filePath);
                string[] texExts = new string[] { ".png", ".jpg", ".jpeg" };
                foreach (string ext in texExts)
                {
                    string texPath = Path.Combine(dir, modelName + ext);
                    if (File.Exists(texPath))
                    {
                        byte[] imgBytes = File.ReadAllBytes(texPath);
                        Texture2D tex = new Texture2D(2, 2);
                        if (ImageConversion.LoadImage(tex, imgBytes))
                        {
                            mat.mainTexture = tex;
                            mat.color = Color.white;
                            break;
                        }
                    }
                }

                mr.sharedMaterial = mat;

                BoxCollider col = root.AddComponent<BoxCollider>();
                col.center = mesh.bounds.center;
                col.size = mesh.bounds.size;

                lastStatusMessage = $"Importado: {modelName} ({mesh.vertexCount} verts)";
                return root;
            }
            catch (Exception e)
            {
                lastStatusMessage = $"Falha ao importar: {e.Message}";
                Debug.LogError($"[RecifeObjImporter] Erro ao importar {filePath}: {e}");
                return null;
            }
        }

        private Mesh ParseObjToMesh(string filePath)
        {
            List<Vector3> rawVerts = new List<Vector3>();
            List<Vector2> rawUvs = new List<Vector2>();
            List<Vector3> rawNormals = new List<Vector3>();

            List<Vector3> outVerts = new List<Vector3>();
            List<Vector2> outUvs = new List<Vector2>();
            List<Vector3> outNormals = new List<Vector3>();
            List<int> outTris = new List<int>();

            CultureInfo ci = CultureInfo.InvariantCulture;

            using (StreamReader sr = new StreamReader(filePath))
            {
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    line = line.Trim();
                    if (line.Length < 2 || line[0] == '#') continue;

                    string[] parts = line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 2) continue;

                    string tag = parts[0];
                    if (tag == "v" && parts.Length >= 4)
                    {
                        float x = float.Parse(parts[1], ci);
                        float y = float.Parse(parts[2], ci);
                        float z = float.Parse(parts[3], ci);
                        rawVerts.Add(new Vector3(-x, y, z)); // Conversão right-handed -> Unity left-handed
                    }
                    else if (tag == "vt" && parts.Length >= 3)
                    {
                        float u = float.Parse(parts[1], ci);
                        float v = float.Parse(parts[2], ci);
                        rawUvs.Add(new Vector2(u, v));
                    }
                    else if (tag == "vn" && parts.Length >= 4)
                    {
                        float nx = float.Parse(parts[1], ci);
                        float ny = float.Parse(parts[2], ci);
                        float nz = float.Parse(parts[3], ci);
                        rawNormals.Add(new Vector3(-nx, ny, nz));
                    }
                    else if (tag == "f" && parts.Length >= 4)
                    {
                        int faceVertCount = parts.Length - 1;
                        int baseIdx = outVerts.Count;

                        for (int i = 0; i < faceVertCount; i++)
                        {
                            string[] idxParts = parts[i + 1].Split('/');
                            int vIdx = ResolveObjIndex(int.Parse(idxParts[0], ci), rawVerts.Count);
                            Vector3 pos = (vIdx >= 0 && vIdx < rawVerts.Count) ? rawVerts[vIdx] : Vector3.zero;
                            outVerts.Add(pos);

                            Vector2 uv = Vector2.zero;
                            if (idxParts.Length > 1 && !string.IsNullOrEmpty(idxParts[1]))
                            {
                                int vtIdx = ResolveObjIndex(int.Parse(idxParts[1], ci), rawUvs.Count);
                                if (vtIdx >= 0 && vtIdx < rawUvs.Count) uv = rawUvs[vtIdx];
                            }
                            outUvs.Add(uv);

                            Vector3 norm = Vector3.up;
                            if (idxParts.Length > 2 && !string.IsNullOrEmpty(idxParts[2]))
                            {
                                int vnIdx = ResolveObjIndex(int.Parse(idxParts[2], ci), rawNormals.Count);
                                if (vnIdx >= 0 && vnIdx < rawNormals.Count) norm = rawNormals[vnIdx];
                            }
                            outNormals.Add(norm);
                        }

                        // Triangulação em leque (suporta triângulos, quads e n-gons) com winding corrigido para Unity
                        for (int i = 1; i < faceVertCount - 1; i++)
                        {
                            outTris.Add(baseIdx);
                            outTris.Add(baseIdx + i + 1);
                            outTris.Add(baseIdx + i);
                        }
                    }
                }
            }

            if (outVerts.Count == 0) return null;

            // Centralizar X/Z e apoiar a base em Y = 0
            Vector3 minB = outVerts[0];
            Vector3 maxB = outVerts[0];
            for (int i = 1; i < outVerts.Count; i++)
            {
                minB = Vector3.Min(minB, outVerts[i]);
                maxB = Vector3.Max(maxB, outVerts[i]);
            }
            Vector3 offset = new Vector3((minB.x + maxB.x) * 0.5f, minB.y, (minB.z + maxB.z) * 0.5f);

            // Auto-escala de segurança se o modelo vier em milímetros (ex: > 80m) ou minúsculo (< 0.1m)
            float maxExtent = Mathf.Max(maxB.x - minB.x, Mathf.Max(maxB.y - minB.y, maxB.z - minB.z));
            float normScale = 1.0f;
            if (maxExtent > 80f) normScale = 6.0f / maxExtent;
            else if (maxExtent > 0.0001f && maxExtent < 0.15f) normScale = 2.0f / maxExtent;

            for (int i = 0; i < outVerts.Count; i++)
            {
                outVerts[i] = (outVerts[i] - offset) * normScale;
            }

            Mesh mesh = new Mesh();
            mesh.name = Path.GetFileNameWithoutExtension(filePath);
            if (outVerts.Count > 65000)
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

            mesh.SetVertices(outVerts);
            mesh.SetUVs(0, outUvs);
            mesh.SetTriangles(outTris, 0);

            if (rawNormals.Count == 0)
                mesh.RecalculateNormals();
            else
                mesh.SetNormals(outNormals);

            mesh.RecalculateBounds();
            return mesh;
        }

        private int ResolveObjIndex(int raw, int count)
        {
            if (raw > 0) return raw - 1;
            if (raw < 0) return count + raw;
            return 0;
        }

        // =========================================================================
        // MINI SERVIDOR HTTP EMBUTIDO PARA SUBIR ARQUIVOS .OBJ DO PC/CELULAR -> QUEST
        // =========================================================================

        public void ToggleUploadServer()
        {
            if (isServerRunning) StopUploadServer();
            else StartUploadServer();
        }

        public void StartUploadServer()
        {
            if (isServerRunning) return;
            try
            {
                localIpAddress = GetLocalIPAddress();
                stopServerFlag = false;
                tcpListener = new TcpListener(IPAddress.Any, uploadServerPort);
                tcpListener.Start();
                isServerRunning = true;

                serverThread = new Thread(ServerLoop) { IsBackground = true };
                serverThread.Start();
                lastStatusMessage = $"Servidor Web ativo: http://{localIpAddress}:{uploadServerPort}";
            }
            catch (Exception e)
            {
                isServerRunning = false;
                lastStatusMessage = $"Erro ao abrir servidor: {e.Message}";
            }
        }

        public void StopUploadServer()
        {
            stopServerFlag = true;
            isServerRunning = false;
            try { tcpListener?.Stop(); } catch { }
            tcpListener = null;
        }

        private void ServerLoop()
        {
            while (!stopServerFlag)
            {
                try
                {
                    if (tcpListener == null || !tcpListener.Pending())
                    {
                        Thread.Sleep(40);
                        continue;
                    }

                    using (TcpClient client = tcpListener.AcceptTcpClient())
                    {
                        client.ReceiveTimeout = 10000;
                        client.SendTimeout = 5000;
                        HandleHttpClient(client);
                    }
                }
                catch
                {
                    if (stopServerFlag) break;
                    Thread.Sleep(100);
                }
            }
        }

        private void HandleHttpClient(TcpClient client)
        {
            using (NetworkStream stream = client.GetStream())
            {
                // Lê cabeçalhos HTTP
                MemoryStream headerBuf = new MemoryStream();
                byte[] b = new byte[1];
                int matched = 0;
                while (stream.Read(b, 0, 1) == 1)
                {
                    headerBuf.WriteByte(b[0]);
                    if ((matched == 0 && b[0] == '\r') || (matched == 1 && b[0] == '\n') ||
                        (matched == 2 && b[0] == '\r') || (matched == 3 && b[0] == '\n'))
                        matched++;
                    else
                        matched = (b[0] == '\r') ? 1 : 0;

                    if (matched == 4 || headerBuf.Length > 16384) break;
                }

                string headerText = Encoding.UTF8.GetString(headerBuf.ToArray());
                if (string.IsNullOrEmpty(headerText)) return;

                string[] headerLines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.None);
                string requestLine = headerLines[0];
                int contentLength = 0;
                foreach (string h in headerLines)
                {
                    if (h.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    {
                        int.TryParse(h.Substring(15).Trim(), out contentLength);
                    }
                }

                if (requestLine.StartsWith("POST /upload", StringComparison.OrdinalIgnoreCase) && contentLength > 0 && contentLength < 40 * 1024 * 1024)
                {
                    // Extrai nome do arquivo da query string ?name=...
                    string fileName = "modelo_importado.obj";
                    int qIdx = requestLine.IndexOf("name=");
                    if (qIdx >= 0)
                    {
                        int endIdx = requestLine.IndexOf(' ', qIdx);
                        string rawName = (endIdx > qIdx) ? requestLine.Substring(qIdx + 5, endIdx - qIdx - 5) : "modelo_importado.obj";
                        fileName = Uri.UnescapeDataString(rawName);
                    }
                    fileName = Path.GetFileName(fileName);
                    if (string.IsNullOrEmpty(fileName)) fileName = "modelo_importado.obj";

                    byte[] body = new byte[contentLength];
                    int totalRead = 0;
                    while (totalRead < contentLength)
                    {
                        int r = stream.Read(body, totalRead, contentLength - totalRead);
                        if (r <= 0) break;
                        totalRead += r;
                    }

                    Directory.CreateDirectory(PrimaryModelsFolder);
                    string savePath = Path.Combine(PrimaryModelsFolder, fileName);
                    File.WriteAllBytes(savePath, body);

                    if (fileName.EndsWith(".obj", StringComparison.OrdinalIgnoreCase))
                    {
                        lock (queueLock)
                        {
                            pendingSpawnQueue.Enqueue(savePath);
                        }
                    }

                    SendHttpResponse(stream, "200 OK", "text/plain; charset=utf-8", $"OK! Arquivo '{fileName}' recebido e inserido no Recife VR!");
                }
                else
                {
                    SendHttpResponse(stream, "200 OK", "text/html; charset=utf-8", BuildUploadHtmlPage());
                }
            }
        }

        private void SendHttpResponse(NetworkStream stream, string status, string contentType, string body)
        {
            byte[] bodyBytes = Encoding.UTF8.GetBytes(body);
            string headers =
                $"HTTP/1.1 {status}\r\n" +
                $"Content-Type: {contentType}\r\n" +
                $"Content-Length: {bodyBytes.Length}\r\n" +
                "Access-Control-Allow-Origin: *\r\n" +
                "Connection: close\r\n\r\n";
            byte[] headerBytes = Encoding.UTF8.GetBytes(headers);
            stream.Write(headerBytes, 0, headerBytes.Length);
            stream.Write(bodyBytes, 0, bodyBytes.Length);
            stream.Flush();
        }

        private string BuildUploadHtmlPage()
        {
            return @"<!DOCTYPE html><html lang='pt-BR'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'>
<title>Recife VR — Upload de Assets 3D (.OBJ)</title>
<style>body{font-family:system-ui,sans-serif;background:#0b1120;color:#e2e8f0;max-width:540px;margin:40px auto;padding:20px}
.card{background:#111827;border:1px solid #1e293b;border-radius:14px;padding:24px;box-shadow:0 10px 30px rgba(0,0,0,.4)}
h1{color:#f59e0b;margin-top:0;font-size:22px}input[type=file]{width:100%;margin:14px 0;color:#cbd5e1}
button{background:#0284c7;color:#fff;border:0;padding:12px 20px;border-radius:8px;font-weight:700;cursor:pointer;width:100%;font-size:15px}
button:hover{background:#0369a1}#msg{margin-top:16px;padding:10px;border-radius:8px;background:#0f172a;font-size:14px}</style></head>
<body><div class='card'><h1>Recife Marco Zero VR — Importar Asset 3D</h1>
<p>Envie um arquivo <b>.OBJ</b> (e opcionalmente uma textura <b>.PNG/.JPG</b> com o mesmo nome) direto para o seu Meta Quest 3S:</p>
<input id='f' type='file' accept='.obj,.png,.jpg,.jpeg' multiple>
<button onclick='up()'>Enviar para o Recife VR</button><div id='msg'>Aguardando arquivo...</div></div>
<script>async function up(){const files=document.getElementById('f').files;const m=document.getElementById('msg');
if(!files.length){m.innerText='Selecione ao menos um arquivo .obj';return;}
for(const f of files){m.innerText='Enviando '+f.name+'...';const buf=await f.arrayBuffer();
const r=await fetch('/upload?name='+encodeURIComponent(f.name),{method:'POST',body:buf});
m.innerText=await r.text();}}</script></body></html>";
        }

        private string GetLocalIPAddress()
        {
            try
            {
                var host = Dns.GetHostEntry(Dns.GetHostName());
                foreach (var ip in host.AddressList)
                {
                    if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                        return ip.ToString();
                }
            }
            catch { }
            return "127.0.0.1";
        }

        private string GenerateSampleObeliskObj()
        {
            // Obelisco / Monólito de Recife em formato .OBJ para teste imediato
            return
@"# Exemplo Obelisco Recife VR
v -0.6 0.0 -0.6
v  0.6 0.0 -0.6
v  0.6 0.0  0.6
v -0.6 0.0  0.6
v -0.35 3.6 -0.35
v  0.35 3.6 -0.35
v  0.35 3.6  0.35
v -0.35 3.6  0.35
v  0.0 4.4  0.0
vt 0 0
vt 1 0
vt 1 1
vt 0 1
f 1/1 2/2 6/3 5/4
f 2/1 3/2 7/3 6/4
f 3/1 4/2 8/3 7/4
f 4/1 1/2 5/3 8/4
f 5/1 6/2 9/3
f 6/1 7/2 9/3
f 7/1 8/2 9/3
f 8/1 5/2 9/3
f 4/1 3/2 2/3 1/4
";
        }
    }
}
