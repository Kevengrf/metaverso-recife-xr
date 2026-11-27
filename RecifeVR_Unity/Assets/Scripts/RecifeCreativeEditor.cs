using UnityEngine;
using UnityEngine.XR;
using System;
using System.IO;
using System.Collections.Generic;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using InputDevice = UnityEngine.XR.InputDevice;
using CommonUsages = UnityEngine.XR.CommonUsages;
using InputDevices = UnityEngine.XR.InputDevices;

namespace RecifeVR
{
    /// <summary>
    /// Modo Editor In-Game (estilo Minecraft Creative + Physics Gun) para Meta Quest 3S, Xbox One S e Mouse/Teclado.
    /// Fluxo super direto:
    /// 1. Aponte a mira central / laser para qualquer ponte, mureta, prédio ou asset 3D (fica destacado em tempo real).
    /// 2. Aperte GATILHO (Trigger / Clique Esquerdo) para selecionar (Varinha Mágica pega o conjunto todo; modo Peça pega pedaço por pedaço).
    /// 3. Aperte GRIP / X / ENTER (ou clique em "AGARRAR E MOVER") para segurar o grupo inteiro no laser:
    ///    - Aponte para onde quer mover — o objeto desliza suavemente seguindo sua mira!
    ///    - Analógico Direito Cima/Baixo (ou Scroll): Aproxima / Afasta o objeto.
    ///    - Analógico Direito Esq/Dir (ou Q/E): Rotaciona o objeto no eixo Y.
    ///    - LB/RB ou +/- (ou modo Escala): Aumenta / Diminui o tamanho.
    ///    - Aperte GRIP / GATILHO / ENTER novamente para SOLTAR e SALVAR na nova posição!
    /// </summary>
    public class RecifeCreativeEditor : MonoBehaviour
    {
        public static RecifeCreativeEditor Instance { get; private set; }

        public enum EditorTool
        {
            Varinha_Magica = 0,
            Selecionar_Peca = 1,
            Mover_No_Laser = 2,
            Rotacionar = 3,
            Escalar = 4,
            Textura_Shader = 5,
            Importar_3D = 6
        }

        [Header("Estado do Editor Creative")]
        public bool isEditorActive = false;
        public EditorTool currentTool = EditorTool.Varinha_Magica;
        public bool isSelectionConfirmed = false;
        public bool isHoldingWithLaser = false;

        [Header("Configurações do Raio e Varinha Mágica")]
        public float maxRayDistance = 280f;
        public float magicWandProximityRadius = 15.0f;
        public float moveStepSpeed = 12.0f;
        public float rotateStepSpeed = 65.0f;
        public float scaleStepSpeed = 0.75f;

        // Distância atual do objeto agarrado na ponta do laser (Physics Gun)
        private float holdDistance = 18.0f;
        private Vector3 holdGrabOffset = Vector3.zero;

        // Cache de renderers editáveis
        private readonly List<MeshRenderer> editableRenderers = new List<MeshRenderer>();
        private float lastCacheTime = -10f;

        // Seleção atual (sempre armazena os GameObjects com Renderer!)
        private readonly List<GameObject> selectedObjects = new List<GameObject>();
        private readonly Dictionary<Renderer, Material[]> originalMaterials = new Dictionary<Renderer, Material[]>();
        private readonly Dictionary<Transform, Transform> originalParents = new Dictionary<Transform, Transform>();

        // Hover preview (estilo Minecraft: destaca o bloco/peça sob a mira!)
        private GameObject hoveredObject;
        private Vector3 lastHitPoint;
        private bool hasValidHit;

        // Pivô temporário quando confirmado/agarrado
        private GameObject selectionPivot;
        private Bounds selectionBounds;
        private string selectionSummaryName = "Nenhum objeto";

        // Histórico Undo
        private struct TransformSnapshot
        {
            public Transform target;
            public Vector3 pos;
            public Quaternion rot;
            public Vector3 scale;
        }
        private readonly Stack<List<TransformSnapshot>> undoStack = new Stack<List<TransformSnapshot>>();

        // Visuais 3D (Laser, Ponto de Impacto, Wireframe de Seleção, Wireframe de Hover e Painel VR)
        private LineRenderer laserLine;
        private GameObject hitDotVisual;
        private LineRenderer boundsWireframe;
        private LineRenderer hoverWireframe;
        private GameObject vrEditorHudRoot;
        private TextMesh vrEditorHudText;

        // Presets de Textura & Shader
        private int currentShaderPresetIndex = 0;
        private readonly string[] shaderPresetNames = new string[]
        {
            "Original (Restaurar)",
            "Pedra Histórica Recife",
            "Asfalto Novo",
            "Concreto Claro",
            "Madeira Nobre",
            "Bronze / Cobre",
            "Ouro Metálico",
            "Vidro Translúcido",
            "Água Estuarina Brilhante",
            "Neon Ciano Emissivo"
        };
        private Material[] shaderPresetMaterials;
        private Material highlightMaterial;

        private int selectedObjFileIndex = 0;
        private string editorNotification = "";
        private float notificationExpireTime = 0f;

        // Debounces independentes para Quest e Xbox (evita travamento entre dispositivos)
        private bool vrTriggerLatched = false;
        private bool vrGripLatched = false;
        private bool vrBtnALatched = false;
        private bool vrBtnXLatched = false;
        private bool gpTriggerLatched = false;
        private bool gpLeftTriggerLatched = false;
        private bool gpLbLatched = false;
        private bool gpRbLatched = false;

        private RecifeVRPlayerController playerController;
        private RecifeRotationGizmo rotationGizmo;
        private bool gizmoConsumedPointer = false;

        void Awake()
        {
            if (Instance == null) Instance = this;
            else if (Instance != this) { Destroy(gameObject); return; }

            playerController = GetComponent<RecifeVRPlayerController>();
            rotationGizmo = GetComponent<RecifeRotationGizmo>();
            if (rotationGizmo == null) rotationGizmo = gameObject.AddComponent<RecifeRotationGizmo>();
            InitMaterialsAndVisuals();
        }

        void Start()
        {
            LoadSavedEdits();
            if (RecifeRuntimeObjImporter.Instance != null)
            {
                RecifeRuntimeObjImporter.Instance.OnModelImported += HandleImportedModel;
            }
        }

        void OnDestroy()
        {
            ReleasePivotKeepWorldTransform();
            if (RecifeRuntimeObjImporter.Instance != null)
            {
                RecifeRuntimeObjImporter.Instance.OnModelImported -= HandleImportedModel;
            }
        }

        private void HandleImportedModel(GameObject importedGo)
        {
            if (importedGo == null) return;
            RefreshEditableCache();
            if (isEditorActive)
            {
                ClearSelection();
                AddObjectAndChildrenToSelection(importedGo);
                ConfirmAndGrabSelection(GetPointerRay());
                Notify($"Modelo 3D importado e agarrado no laser: {importedGo.name}");
            }
        }

        public void SetEditorActive(bool active)
        {
            if (isEditorActive == active) return;
            isEditorActive = active;

            if (isEditorActive)
            {
                RefreshEditableCache();
                if (playerController != null && playerController.currentMode == RecifeVRPlayerController.LocomotionMode.Veiculo_Urbano_Recife)
                {
                    playerController.currentMode = RecifeVRPlayerController.LocomotionMode.Modo_Voo_Drone_360;
                }
                Notify("MODO EDITOR CREATIVE! Aponte + Gatilho p/ selecionar | Grip/X p/ AGARRAR E MOVER!");
            }
            else
            {
                ClearSelection();
                if (laserLine != null) laserLine.enabled = false;
                if (hitDotVisual != null) hitDotVisual.SetActive(false);
                if (boundsWireframe != null) boundsWireframe.enabled = false;
                if (hoverWireframe != null) hoverWireframe.enabled = false;
                if (rotationGizmo != null) rotationGizmo.SetVisible(false);
                if (vrEditorHudRoot != null) vrEditorHudRoot.SetActive(false);
            }
        }

        public void ToggleEditorMode() => SetEditorActive(!isEditorActive);

        private void Notify(string msg)
        {
            editorNotification = msg;
            notificationExpireTime = Time.time + 5.0f;
        }

        // =========================================================================
        // VISUAIS 3D (LASER, WIREFRAME DE HOVER, WIREFRAME DE SELEÇÃO E HUD VR)
        // =========================================================================

        private void InitMaterialsAndVisuals()
        {
            Shader std = Shader.Find("Standard") ?? Shader.Find("Universal Render Pipeline/Lit");
            Shader unlit = Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default") ?? std;

            highlightMaterial = new Material(std);
            highlightMaterial.color = new Color(0.18f, 0.88f, 1.0f, 1.0f);
            highlightMaterial.EnableKeyword("_EMISSION");
            if (highlightMaterial.HasProperty("_EmissionColor"))
                highlightMaterial.SetColor("_EmissionColor", new Color(0.08f, 0.55f, 0.78f));

            shaderPresetMaterials = new Material[shaderPresetNames.Length];
            shaderPresetMaterials[0] = null;
            shaderPresetMaterials[1] = MakePresetMat(std, new Color(0.76f, 0.72f, 0.64f), 0.20f, 0.0f);
            shaderPresetMaterials[2] = MakePresetMat(std, new Color(0.16f, 0.17f, 0.19f), 0.28f, 0.0f);
            shaderPresetMaterials[3] = MakePresetMat(std, new Color(0.88f, 0.88f, 0.86f), 0.30f, 0.0f);
            shaderPresetMaterials[4] = MakePresetMat(std, new Color(0.42f, 0.24f, 0.13f), 0.32f, 0.0f);
            shaderPresetMaterials[5] = MakePresetMat(std, new Color(0.48f, 0.36f, 0.22f), 0.65f, 0.75f);
            shaderPresetMaterials[6] = MakePresetMat(std, new Color(0.95f, 0.78f, 0.25f), 0.85f, 0.90f);

            Material glass = MakePresetMat(std, new Color(0.45f, 0.78f, 0.92f, 0.42f), 0.92f, 0.10f);
            SetupTransparentMaterial(glass);
            shaderPresetMaterials[7] = glass;

            Material water = MakePresetMat(std, new Color(0.08f, 0.48f, 0.60f, 0.75f), 0.95f, 0.15f);
            SetupTransparentMaterial(water);
            shaderPresetMaterials[8] = water;

            Material neon = MakePresetMat(std, new Color(0.10f, 0.95f, 1.0f), 0.80f, 0.20f);
            neon.EnableKeyword("_EMISSION");
            if (neon.HasProperty("_EmissionColor"))
                neon.SetColor("_EmissionColor", new Color(0.10f, 0.85f, 1.0f) * 1.6f);
            shaderPresetMaterials[9] = neon;

            // 1. Raio Laser 3D
            GameObject laserGo = new GameObject("Editor_Laser_Pointer");
            laserGo.transform.SetParent(null);
            laserLine = laserGo.AddComponent<LineRenderer>();
            laserLine.positionCount = 2;
            laserLine.startWidth = 0.018f;
            laserLine.endWidth = 0.010f;
            laserLine.material = new Material(unlit) { color = new Color(0.15f, 0.92f, 1.0f) };
            laserLine.enabled = false;

            // 2. Ponto de impacto do laser
            hitDotVisual = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            hitDotVisual.name = "Editor_Laser_HitDot";
            hitDotVisual.transform.localScale = Vector3.one * 0.26f;
            Destroy(hitDotVisual.GetComponent<Collider>());
            hitDotVisual.GetComponent<Renderer>().sharedMaterial = new Material(unlit) { color = new Color(1.0f, 0.85f, 0.15f) };
            hitDotVisual.SetActive(false);

            // 3. Wireframe da Seleção (Magnitude 3D)
            boundsWireframe = CreateWireframeRenderer("Editor_Selection_Bounds_Wireframe", unlit, new Color(0.20f, 1.0f, 0.45f), 0.08f);

            // 4. Wireframe de Hover (estilo Minecraft: mostra contorno branco/amarelo no objeto que você está olhando!)
            hoverWireframe = CreateWireframeRenderer("Editor_Hover_Bounds_Wireframe", unlit, new Color(1.0f, 0.95f, 0.35f), 0.05f);

            // 5. Painel HUD 3D Flutuante do Editor no VR
            vrEditorHudRoot = new GameObject("Editor_VR_Status_Panel");
            vrEditorHudRoot.transform.SetParent(null);

            GameObject bg = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bg.name = "Editor_VR_Panel_BG";
            bg.transform.SetParent(vrEditorHudRoot.transform, false);
            bg.transform.localScale = new Vector3(1.25f, 0.58f, 0.02f);
            Destroy(bg.GetComponent<Collider>());
            bg.GetComponent<Renderer>().sharedMaterial = new Material(unlit) { color = new Color(0.03f, 0.07f, 0.14f, 0.92f) };

            GameObject txtGo = new GameObject("Editor_VR_Panel_Text");
            txtGo.transform.SetParent(vrEditorHudRoot.transform, false);
            txtGo.transform.localPosition = new Vector3(0f, 0f, -0.02f);
            txtGo.transform.localScale = Vector3.one * 0.017f;
            vrEditorHudText = txtGo.AddComponent<TextMesh>();
            vrEditorHudText.alignment = TextAlignment.Center;
            vrEditorHudText.anchor = TextAnchor.MiddleCenter;
            vrEditorHudText.fontSize = 22;
            vrEditorHudText.color = Color.white;

            vrEditorHudRoot.SetActive(false);
        }

        private LineRenderer CreateWireframeRenderer(string objName, Shader unlit, Color col, float width)
        {
            GameObject go = new GameObject(objName);
            go.transform.SetParent(null);
            LineRenderer lr = go.AddComponent<LineRenderer>();
            lr.positionCount = 16;
            lr.startWidth = width;
            lr.endWidth = width;
            lr.material = new Material(unlit) { color = col };
            lr.enabled = false;
            return lr;
        }

        private Material MakePresetMat(Shader s, Color c, float gloss, float metallic)
        {
            Material m = new Material(s);
            m.color = c;
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", gloss);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", gloss);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            return m;
        }

        private void SetupTransparentMaterial(Material m)
        {
            if (m.HasProperty("_Mode"))
            {
                m.SetFloat("_Mode", 3);
                m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                m.SetInt("_ZWrite", 0);
                m.DisableKeyword("_ALPHATEST_ON");
                m.EnableKeyword("_ALPHABLEND_ON");
                m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                m.renderQueue = 3000;
            }
        }

        // =========================================================================
        // LOOP PRINCIPAL DO EDITOR CREATIVE
        // =========================================================================

        void Update()
        {
            if (!isEditorActive) return;
            if (playerController != null && !playerController.isGameActive)
            {
                if (laserLine != null) laserLine.enabled = false;
                if (hitDotVisual != null) hitDotVisual.SetActive(false);
                if (hoverWireframe != null) hoverWireframe.enabled = false;
                if (vrEditorHudRoot != null) vrEditorHudRoot.SetActive(false);
                return;
            }

            if (Time.time - lastCacheTime > 8.0f || editableRenderers.Count == 0)
            {
                RefreshEditableCache();
            }

            Ray pointerRay = GetPointerRay();
            UpdatePointerRaycast(pointerRay);
            UpdateRotationGizmo(pointerRay);
            HandleEditorInputs(pointerRay);
            UpdateLaserGrabFollow(pointerRay);
            UpdateWireframes();
            UpdateVrEditorHud();
        }

        private void UpdateRotationGizmo(Ray pointerRay)
        {
            gizmoConsumedPointer = false;
            if (rotationGizmo == null) return;

            bool showGizmo = (currentTool == EditorTool.Rotacionar && selectedObjects.Count > 0 && !isHoldingWithLaser);
            if (!showGizmo)
            {
                rotationGizmo.SetVisible(false);
                return;
            }

            if (!isSelectionConfirmed || selectionPivot == null)
            {
                ConfirmSelectionInternal();
            }

            bool down = false, held = false, up = false;

            // Mouse Esquerdo (fora da barra OnGUI)
#if ENABLE_INPUT_SYSTEM
            var mouse = Mouse.current;
            if (mouse != null)
            {
                Vector2 mp = mouse.position.ReadValue();
                bool overGui = (Cursor.lockState != CursorLockMode.Locked && mp.x < 335f && mp.y > Screen.height - 475f);
                if (!overGui)
                {
                    if (mouse.leftButton.wasPressedThisFrame) down = true;
                    if (mouse.leftButton.isPressed) held = true;
                    if (mouse.leftButton.wasReleasedThisFrame) up = true;
                }
            }
            var gp = Gamepad.current;
            if (gp != null)
            {
                float rt = gp.rightTrigger.ReadValue();
                if (rt > 0.55f) held = true;
                if (rt > 0.55f && !gpTriggerLatched) down = true;
            }
#endif
            // Meta Quest Gatilho Direito
            InputDevice rightHand = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            if (rightHand.isValid && rightHand.TryGetFeatureValue(CommonUsages.trigger, out float vrTrig))
            {
                if (vrTrig > 0.55f) held = true;
                if (vrTrig > 0.55f && !vrTriggerLatched) down = true;
                if (vrTrig < 0.25f && vrTriggerLatched) up = true;
            }

            gizmoConsumedPointer = rotationGizmo.UpdateGizmo(selectionPivot.transform, selectionBounds, pointerRay, down, held, up);
            if (rotationGizmo.IsDragging)
            {
                Notify($"Girando Eixo {rotationGizmo.draggingAxis}: {rotationGizmo.LastDragAngleDeg:F1}° (Solte p/ fixar)");
            }
        }

        private Ray GetPointerRay()
        {
            // 1. No Meta Quest: usa a mão direita se tiver posição/tracking real (não zerada)
            InputDevice rightHand = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            if (rightHand.isValid &&
                rightHand.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 handLocalPos) &&
                rightHand.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion handLocalRot) &&
                handLocalPos.sqrMagnitude > 0.0005f)
            {
                Transform rig = (playerController != null && playerController.cameraRigOffset != null)
                    ? playerController.cameraRigOffset
                    : transform;
                Vector3 worldPos = rig.TransformPoint(handLocalPos);
                Vector3 worldDir = rig.TransformDirection(handLocalRot * Vector3.forward);
                return new Ray(worldPos, worldDir);
            }

            // 2. Mira central da câmera (funciona perfeitamente no Xbox One S, VR sem controle na mão e Mouse travado!)
            Camera cam = Camera.main;
            if (cam != null)
            {
#if ENABLE_INPUT_SYSTEM
                if (!UnityEngine.XR.XRSettings.isDeviceActive && Cursor.lockState != CursorLockMode.Locked && Mouse.current != null)
                {
                    Vector2 mp = Mouse.current.position.ReadValue();
                    return cam.ScreenPointToRay(mp);
                }
#endif
                return new Ray(cam.transform.position, cam.transform.forward);
            }

            return new Ray(transform.position + Vector3.up * 1.6f, transform.forward);
        }

        private void RefreshEditableCache()
        {
            editableRenderers.Clear();
            lastCacheTime = Time.time;

            MeshRenderer[] all = FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);
            foreach (var r in all)
            {
                if (r == null || !r.gameObject.activeInHierarchy) continue;
                if (IsIgnoredForEditing(r.transform)) continue;
                editableRenderers.Add(r);
            }
        }

        private bool IsIgnoredForEditing(Transform t)
        {
            if (t == null) return true;
            if (t.IsChildOf(transform)) return true;
            if (vrEditorHudRoot != null && t.IsChildOf(vrEditorHudRoot.transform)) return true;
            if (playerController != null && playerController.headLockedMenuRoot != null && t.IsChildOf(playerController.headLockedMenuRoot.transform)) return true;

            string n = t.name;
            if (n.StartsWith("Editor_") || n.StartsWith("GTA_") || n.Contains("HeadLocked_") || n.Contains("Skybox")) return true;
            if (n.Contains("Superficie_Aguas") || n.Contains("Plano_Chao") || n.Contains("Chao_Ilha") || n.Contains("Ground_") || n.Contains("Asfalto_Base")) return true;

            if (t.GetComponentInParent<RecifeVehicle>() != null) return true;
            return false;
        }

        private void UpdatePointerRaycast(Ray ray)
        {
            // Quando está segurando/movendo um objeto no laser, aponta o laser diretamente para o centro do objeto agarrado!
            if (isHoldingWithLaser && selectionPivot != null)
            {
                hasValidHit = true;
                hoveredObject = null;
                lastHitPoint = selectionPivot.transform.position;

                if (laserLine != null)
                {
                    laserLine.enabled = true;
                    laserLine.SetPosition(0, ray.origin + ray.direction * 0.15f);
                    laserLine.SetPosition(1, selectionPivot.transform.position);
                    laserLine.material.color = new Color(0.20f, 1.0f, 0.45f); // Verde Physics Gun ativo!
                }
                if (hitDotVisual != null)
                {
                    hitDotVisual.SetActive(true);
                    hitDotVisual.transform.position = selectionPivot.transform.position;
                    hitDotVisual.transform.localScale = Vector3.one * 0.35f;
                }
                return;
            }

            hasValidHit = RaycastEditable(ray, out GameObject hitGo, out Vector3 hitPt);
            hoveredObject = hitGo;
            lastHitPoint = hitPt;

            if (laserLine != null)
            {
                laserLine.enabled = true;
                laserLine.SetPosition(0, ray.origin + ray.direction * 0.15f);
                laserLine.SetPosition(1, hasValidHit ? hitPt : ray.origin + ray.direction * 65f);

                Color laserCol = currentTool == EditorTool.Varinha_Magica
                    ? new Color(1.0f, 0.80f, 0.18f)
                    : (isSelectionConfirmed ? new Color(0.25f, 1.0f, 0.45f) : new Color(0.15f, 0.88f, 1.0f));
                laserLine.material.color = laserCol;
            }

            if (hitDotVisual != null)
            {
                hitDotVisual.SetActive(hasValidHit);
                if (hasValidHit)
                {
                    hitDotVisual.transform.position = hitPt;
                    float dist = Vector3.Distance(ray.origin, hitPt);
                    hitDotVisual.transform.localScale = Vector3.one * Mathf.Clamp(dist * 0.015f, 0.12f, 0.70f);
                }
            }
        }

        /// <summary>
        /// Raycast direto em todos os MeshRenderers editáveis (ignora o chão gigante para nunca bloquear pontes/muretas/prédios).
        /// </summary>
        private bool RaycastEditable(Ray ray, out GameObject bestHit, out Vector3 bestPoint)
        {
            bestHit = null;
            bestPoint = Vector3.zero;
            float bestDist = maxRayDistance;

            for (int i = 0; i < editableRenderers.Count; i++)
            {
                MeshRenderer mr = editableRenderers[i];
                if (mr == null || !mr.enabled || !mr.gameObject.activeInHierarchy) continue;

                // Se já estiver segurando este objeto no pivô, ignora no raycast
                if (selectionPivot != null && mr.transform.IsChildOf(selectionPivot.transform)) continue;

                Bounds b = mr.bounds;
                // Ignora planos horizontais gigantes (chão/mar/malha de piso)
                if (b.size.x > 250f && b.size.z > 250f && b.size.y < 3.0f) continue;

                if (b.IntersectRay(ray, out float dist))
                {
                    if (dist > 0.25f && dist < bestDist)
                    {
                        bestDist = dist;
                        bestHit = mr.gameObject;
                        bestPoint = ray.origin + ray.direction * dist;
                    }
                }
            }

            // Fallback com Physics.Raycast caso seja um objeto com collider novo
            if (bestHit == null && Physics.Raycast(ray, out RaycastHit physHit, maxRayDistance))
            {
                if (!IsIgnoredForEditing(physHit.transform))
                {
                    Bounds cb = physHit.collider.bounds;
                    if (!(cb.size.x > 250f && cb.size.z > 250f && cb.size.y < 3.0f))
                    {
                        bestHit = physHit.collider.gameObject;
                        bestPoint = physHit.point;
                    }
                }
            }

            return bestHit != null;
        }

        // =========================================================================
        // SELEÇÃO (VARINHA MÁGICA + PEÇA-A-PEÇA) & AGARRAR NO LASER (PHYSICS GUN)
        // =========================================================================

        public void TriggerSelectAtPointer(Ray ray)
        {
            // Se já está segurando o objeto no laser, apertar gatilho SOLTA e SALVA!
            if (isHoldingWithLaser)
            {
                StopHoldingAndSave();
                return;
            }

            if (!hasValidHit || hoveredObject == null)
            {
                Notify("Aponte a mira/laser para uma ponte, mureta, prédio ou asset 3D.");
                return;
            }

            if (isSelectionConfirmed && (currentTool == EditorTool.Selecionar_Peca || currentTool == EditorTool.Varinha_Magica))
            {
                ReleasePivotKeepWorldTransform();
            }

            if (currentTool == EditorTool.Varinha_Magica)
            {
                MagicWandSelect(hoveredObject);
            }
            else if (currentTool == EditorTool.Mover_No_Laser)
            {
                // No modo Mover no Laser, clicar num objeto já seleciona com Varinha Mágica E AGARRA NA HORA!
                if (selectedObjects.Count == 0) MagicWandSelect(hoveredObject);
                ConfirmAndGrabSelection(ray);
            }
            else
            {
                ToggleObjectInSelection(hoveredObject);
            }
        }

        private void ToggleObjectInSelection(GameObject go)
        {
            if (go == null) return;
            if (selectedObjects.Contains(go))
            {
                RemoveObjectAndChildrenFromSelection(go);
                Notify($"Removido: {go.name} ({selectedObjects.Count} peças)");
            }
            else
            {
                AddObjectAndChildrenToSelection(go);
                selectionSummaryName = go.name;
                Notify($"Selecionado: {go.name} ({selectedObjects.Count} peças) | Grip/X p/ MOVER!");
            }
            RecalculateSelectionBounds();
        }

        public void MagicWandSelect(GameObject seed)
        {
            if (seed == null) return;

            Transform semanticGroup = FindSemanticGroupRoot(seed.transform);
            if (semanticGroup != null)
            {
                int before = selectedObjects.Count;
                AddObjectAndChildrenToSelection(semanticGroup.gameObject);
                int added = selectedObjects.Count - before;
                selectionSummaryName = semanticGroup.name;
                RecalculateSelectionBounds();
                Notify($"Varinha Mágica: '{semanticGroup.name}' ({selectedObjects.Count} peças) | Grip/X p/ AGARRAR E MOVER!");
                return;
            }

            string seedPrefix = ExtractSemanticPrefix(seed.name);
            Renderer seedRend = seed.GetComponentInChildren<Renderer>();
            Material seedMat = (seedRend != null) ? seedRend.sharedMaterial : null;

            Queue<GameObject> queue = new Queue<GameObject>();
            HashSet<GameObject> visited = new HashSet<GameObject>();
            queue.Enqueue(seed);
            visited.Add(seed);

            int addedCount = 0;
            int safetyLimit = 140;

            while (queue.Count > 0 && addedCount < safetyLimit)
            {
                GameObject curr = queue.Dequeue();
                if (!selectedObjects.Contains(curr))
                {
                    AddSingleRendererObject(curr);
                    addedCount++;
                }

                Renderer currRend = curr.GetComponent<Renderer>();
                if (currRend == null) continue;
                Bounds currBounds = currRend.bounds;
                currBounds.Expand(magicWandProximityRadius);

                for (int i = 0; i < editableRenderers.Count; i++)
                {
                    MeshRenderer cand = editableRenderers[i];
                    if (cand == null || visited.Contains(cand.gameObject)) continue;
                    if (!currBounds.Intersects(cand.bounds)) continue;

                    bool samePrefix = !string.IsNullOrEmpty(seedPrefix) &&
                                      ExtractSemanticPrefix(cand.name).Equals(seedPrefix, StringComparison.OrdinalIgnoreCase);
                    bool sameMat = (seedMat != null && cand.sharedMaterial == seedMat);

                    if (samePrefix || sameMat)
                    {
                        visited.Add(cand.gameObject);
                        queue.Enqueue(cand.gameObject);
                    }
                }
            }

            selectionSummaryName = string.IsNullOrEmpty(seedPrefix) ? seed.name : $"{seedPrefix}* (Grupo)";
            RecalculateSelectionBounds();
            Notify($"Varinha Mágica: {selectedObjects.Count} peças de '{selectionSummaryName}' | Grip/X p/ MOVER!");
        }

        private Transform FindSemanticGroupRoot(Transform t)
        {
            Transform curr = t;
            Transform bestGroup = null;

            while (curr != null)
            {
                string n = curr.name;
                if (n.StartsWith("Recife_") || n.StartsWith("00_") || n.StartsWith("01_") || n.StartsWith("02_") ||
                    n.StartsWith("03_") || n.StartsWith("04_") || n.StartsWith("05_") || n.Contains("Root") || n.Contains("City"))
                {
                    break;
                }

                if (curr.GetComponent<RecifeBuildingMetadata>() != null ||
                    n.StartsWith("Ponte_") || n.StartsWith("Semaforo_") || n.StartsWith("Abrigo_Onibus") ||
                    n.StartsWith("Totem_") || n.StartsWith("Coluna_De_Cristal") || n.StartsWith("Serpente_") ||
                    n.StartsWith("Imported3D_") || n.StartsWith("Mureta_") || n.StartsWith("[Q"))
                {
                    bestGroup = curr;
                }

                curr = curr.parent;
            }
            return bestGroup;
        }

        private string ExtractSemanticPrefix(string objName)
        {
            if (string.IsNullOrEmpty(objName)) return "";
            string[] tokens = objName.Split('_');
            if (tokens.Length >= 2) return $"{tokens[0]}_{tokens[1]}";
            return tokens[0];
        }

        /// <summary>
        /// Sempre seleciona TODOS os MeshRenderers do objeto e seus filhos (corrige bug de objetos cujo collider está no pai!).
        /// </summary>
        private void AddObjectAndChildrenToSelection(GameObject go)
        {
            if (go == null) return;
            MeshRenderer[] rends = go.GetComponentsInChildren<MeshRenderer>(false);
            if (rends != null && rends.Length > 0)
            {
                foreach (var r in rends)
                {
                    if (r != null && !IsIgnoredForEditing(r.transform))
                        AddSingleRendererObject(r.gameObject);
                }
            }
            else
            {
                AddSingleRendererObject(go);
            }
        }

        private void AddSingleRendererObject(GameObject go)
        {
            if (go == null || selectedObjects.Contains(go)) return;
            selectedObjects.Add(go);

            Renderer r = go.GetComponent<Renderer>();
            if (r != null && !originalMaterials.ContainsKey(r))
            {
                originalMaterials[r] = r.sharedMaterials;
                Material[] hl = new Material[r.sharedMaterials.Length];
                for (int i = 0; i < hl.Length; i++) hl[i] = highlightMaterial;
                r.sharedMaterials = hl;
            }
        }

        private void RemoveObjectAndChildrenFromSelection(GameObject go)
        {
            if (go == null) return;
            Renderer[] rends = go.GetComponentsInChildren<Renderer>(false);
            if (rends != null && rends.Length > 0)
            {
                foreach (var r in rends) RemoveSingleRendererObject(r.gameObject);
            }
            RemoveSingleRendererObject(go);
        }

        private void RemoveSingleRendererObject(GameObject go)
        {
            if (go == null || !selectedObjects.Contains(go)) return;
            selectedObjects.Remove(go);

            Renderer r = go.GetComponent<Renderer>();
            if (r != null && originalMaterials.TryGetValue(r, out Material[] orig))
            {
                r.sharedMaterials = orig;
                originalMaterials.Remove(r);
            }
        }

        public void ClearSelection()
        {
            isHoldingWithLaser = false;
            ReleasePivotKeepWorldTransform();

            foreach (var kvp in originalMaterials)
            {
                if (kvp.Key != null) kvp.Key.sharedMaterials = kvp.Value;
            }
            originalMaterials.Clear();
            selectedObjects.Clear();
            isSelectionConfirmed = false;
            selectionSummaryName = "Nenhum objeto";
            if (boundsWireframe != null) boundsWireframe.enabled = false;
        }

        /// <summary>
        /// Confirma a seleção E agarra imediatamente o grupo no laser (estilo Minecraft / Physics Gun)!
        /// </summary>
        public void ConfirmAndGrabSelection(Ray pointerRay)
        {
            if (selectedObjects.Count == 0)
            {
                // Se nada estiver selecionado ainda, mas estiver mirando em algo, seleciona e já agarra na hora!
                if (hasValidHit && hoveredObject != null)
                {
                    MagicWandSelect(hoveredObject);
                }
                else
                {
                    Notify("Aponte para um objeto primeiro para selecionar e mover!");
                    return;
                }
            }

            if (!isSelectionConfirmed || selectionPivot == null)
            {
                ConfirmSelectionInternal();
            }

            if (selectionPivot != null)
            {
                isHoldingWithLaser = true;
                currentTool = EditorTool.Mover_No_Laser;
                holdDistance = Mathf.Clamp(Vector3.Distance(pointerRay.origin, selectionPivot.transform.position), 3.0f, 180.0f);
                Vector3 rayTarget = pointerRay.origin + pointerRay.direction * holdDistance;
                holdGrabOffset = selectionPivot.transform.position - rayTarget;
                Notify("AGARRADO! Aponte para mover | Analógico Dir: Distância/Girar | Grip/Gatilho: Soltar e Salvar");
            }
        }

        private void ConfirmSelectionInternal()
        {
            RecalculateSelectionBounds();
            PushUndoSnapshot();

            selectionPivot = new GameObject("Editor_Selection_Pivot");
            selectionPivot.transform.position = selectionBounds.center;
            selectionPivot.transform.rotation = Quaternion.identity;
            selectionPivot.transform.localScale = Vector3.one;

            originalParents.Clear();
            foreach (GameObject go in selectedObjects)
            {
                if (go == null) continue;
                bool parentAlsoSelected = false;
                Transform p = go.transform.parent;
                while (p != null)
                {
                    if (selectedObjects.Contains(p.gameObject)) { parentAlsoSelected = true; break; }
                    p = p.parent;
                }

                if (!parentAlsoSelected)
                {
                    originalParents[go.transform] = go.transform.parent;
                    go.transform.SetParent(selectionPivot.transform, true);
                }
            }
            isSelectionConfirmed = true;
        }

        public void StopHoldingAndSave()
        {
            isHoldingWithLaser = false;
            SaveEditsToDisk();
            Notify("Posição salva! Aponte para outro objeto ou aperte Grip/X para mover de novo.");
        }

        private void UpdateLaserGrabFollow(Ray pointerRay)
        {
            if (!isHoldingWithLaser || selectionPivot == null) return;

            Vector3 targetPos = pointerRay.origin + pointerRay.direction * holdDistance + holdGrabOffset;
            // Mantém suavidade para não tremer a mão no VR
            selectionPivot.transform.position = Vector3.Lerp(selectionPivot.transform.position, targetPos, Time.deltaTime * 14f);
        }

        private void ReleasePivotKeepWorldTransform()
        {
            if (selectionPivot == null) return;
            foreach (var kvp in originalParents)
            {
                if (kvp.Key != null) kvp.Key.SetParent(kvp.Value, true);
            }
            originalParents.Clear();
            Destroy(selectionPivot);
            selectionPivot = null;
            isSelectionConfirmed = false;
            isHoldingWithLaser = false;
        }

        private void RecalculateSelectionBounds()
        {
            if (selectedObjects.Count == 0)
            {
                selectionBounds = new Bounds(Vector3.zero, Vector3.zero);
                return;
            }

            bool initialized = false;
            Bounds total = new Bounds();
            for (int i = 0; i < selectedObjects.Count; i++)
            {
                GameObject go = selectedObjects[i];
                if (go == null) continue;
                Renderer[] rends = go.GetComponentsInChildren<Renderer>(false);
                foreach (var r in rends)
                {
                    if (r == null) continue;
                    if (!initialized) { total = r.bounds; initialized = true; }
                    else total.Encapsulate(r.bounds);
                }
            }
            selectionBounds = total;
        }

        private void UpdateWireframes()
        {
            // 1. Wireframe da seleção atual
            if (boundsWireframe != null)
            {
                if (selectedObjects.Count == 0)
                {
                    boundsWireframe.enabled = false;
                }
                else
                {
                    RecalculateSelectionBounds();
                    DrawBoxOnLineRenderer(boundsWireframe, selectionBounds,
                        isHoldingWithLaser ? new Color(0.20f, 1.0f, 0.45f) : new Color(0.15f, 0.88f, 1.0f));
                }
            }

            // 2. Wireframe de Hover (estilo Minecraft: mostra exatamente o objeto sob a mira!)
            if (hoverWireframe != null)
            {
                if (!isHoldingWithLaser && hasValidHit && hoveredObject != null && !selectedObjects.Contains(hoveredObject))
                {
                    Renderer r = hoveredObject.GetComponentInChildren<Renderer>();
                    if (r != null)
                    {
                        DrawBoxOnLineRenderer(hoverWireframe, r.bounds, new Color(1.0f, 0.92f, 0.25f));
                    }
                    else hoverWireframe.enabled = false;
                }
                else
                {
                    hoverWireframe.enabled = false;
                }
            }
        }

        private void DrawBoxOnLineRenderer(LineRenderer lr, Bounds b, Color col)
        {
            Vector3 c = b.center;
            Vector3 e = b.extents + Vector3.one * 0.08f;

            Vector3 p0 = c + new Vector3(-e.x, -e.y, -e.z);
            Vector3 p1 = c + new Vector3( e.x, -e.y, -e.z);
            Vector3 p2 = c + new Vector3( e.x, -e.y,  e.z);
            Vector3 p3 = c + new Vector3(-e.x, -e.y,  e.z);
            Vector3 p4 = c + new Vector3(-e.x,  e.y, -e.z);
            Vector3 p5 = c + new Vector3( e.x,  e.y, -e.z);
            Vector3 p6 = c + new Vector3( e.x,  e.y,  e.z);
            Vector3 p7 = c + new Vector3(-e.x,  e.y,  e.z);

            lr.enabled = true;
            lr.material.color = col;
            lr.SetPositions(new Vector3[]
            {
                p0, p1, p2, p3, p0,
                p4, p5, p1, p5, p6,
                p2, p6, p7, p3, p7, p4
            });
        }

        // =========================================================================
        // SHADERS, DUPLICAR, DELETAR, UNDO, SALVAR & IMPORTAR .OBJ
        // =========================================================================

        public void ApplyShaderPreset(int presetIndex)
        {
            if (selectedObjects.Count == 0) { Notify("Selecione um objeto para trocar a textura/shader."); return; }

            currentShaderPresetIndex = ((presetIndex % shaderPresetNames.Length) + shaderPresetNames.Length) % shaderPresetNames.Length;
            Material chosen = shaderPresetMaterials[currentShaderPresetIndex];

            foreach (GameObject go in selectedObjects)
            {
                if (go == null) continue;
                Renderer r = go.GetComponent<Renderer>();
                if (r == null) continue;

                if (chosen == null)
                {
                    if (originalMaterials.TryGetValue(r, out Material[] orig)) r.sharedMaterials = orig;
                }
                else
                {
                    Material[] mats = new Material[r.sharedMaterials.Length];
                    for (int i = 0; i < mats.Length; i++) mats[i] = chosen;
                    r.sharedMaterials = mats;
                    originalMaterials[r] = mats;
                }
            }
            Notify($"Shader aplicado: {shaderPresetNames[currentShaderPresetIndex]}");
        }

        public void DuplicateSelected()
        {
            if (selectedObjects.Count == 0) return;
            if (!isSelectionConfirmed) ConfirmSelectionInternal();
            if (selectionPivot == null) return;

            GameObject clonePivot = Instantiate(selectionPivot, selectionPivot.transform.position + Vector3.right * 4.0f, selectionPivot.transform.rotation);
            clonePivot.name = $"Duplicado_{selectionSummaryName}";

            List<GameObject> newObjs = new List<GameObject>();
            foreach (MeshRenderer mr in clonePivot.GetComponentsInChildren<MeshRenderer>())
                newObjs.Add(mr.gameObject);

            ClearSelection();
            foreach (var obj in newObjs)
            {
                obj.transform.SetParent(null, true);
                AddSingleRendererObject(obj);
            }
            Destroy(clonePivot);
            RefreshEditableCache();
            ConfirmAndGrabSelection(GetPointerRay());
            Notify($"Duplicado ({newObjs.Count} peças) e agarrado no laser!");
        }

        public void DeleteSelected()
        {
            if (selectedObjects.Count == 0) return;
            ReleasePivotKeepWorldTransform();
            int count = selectedObjects.Count;
            foreach (var go in selectedObjects)
            {
                if (go != null) go.SetActive(false);
            }
            originalMaterials.Clear();
            selectedObjects.Clear();
            isSelectionConfirmed = false;
            RefreshEditableCache();
            Notify($"Removidas {count} peças.");
        }

        private void PushUndoSnapshot()
        {
            List<TransformSnapshot> snap = new List<TransformSnapshot>();
            foreach (var go in selectedObjects)
            {
                if (go == null) continue;
                snap.Add(new TransformSnapshot
                {
                    target = go.transform,
                    pos = go.transform.position,
                    rot = go.transform.rotation,
                    scale = go.transform.localScale
                });
            }
            undoStack.Push(snap);
        }

        public void UndoLastTransform()
        {
            if (undoStack.Count == 0) { Notify("Nada para desfazer."); return; }
            ReleasePivotKeepWorldTransform();
            var snap = undoStack.Pop();
            foreach (var item in snap)
            {
                if (item.target != null)
                {
                    item.target.position = item.pos;
                    item.target.rotation = item.rot;
                    item.target.localScale = item.scale;
                }
            }
            Notify("Última transformação desfeita (Undo).");
        }

        [Serializable]
        private class SavedTransformEntry { public string path; public Vector3 pos; public Quaternion rot; public Vector3 scale; }
        [Serializable]
        private class SavedEditorLayout { public List<SavedTransformEntry> entries = new List<SavedTransformEntry>(); }

        private string SaveFilePath => Path.Combine(Application.persistentDataPath, "recife_editor_overrides.json");

        public void SaveEditsToDisk()
        {
            try
            {
                bool wasConfirmed = isSelectionConfirmed;
                ReleasePivotKeepWorldTransform();

                SavedEditorLayout layout = new SavedEditorLayout();
                foreach (var go in selectedObjects)
                {
                    if (go == null) continue;
                    layout.entries.Add(new SavedTransformEntry
                    {
                        path = GetHierarchyPath(go.transform),
                        pos = go.transform.position,
                        rot = go.transform.rotation,
                        scale = go.transform.localScale
                    });
                }

                if (File.Exists(SaveFilePath))
                {
                    var prev = JsonUtility.FromJson<SavedEditorLayout>(File.ReadAllText(SaveFilePath));
                    if (prev != null && prev.entries != null)
                    {
                        foreach (var oldE in prev.entries)
                        {
                            if (!layout.entries.Exists(e => e.path == oldE.path))
                                layout.entries.Add(oldE);
                        }
                    }
                }

                File.WriteAllText(SaveFilePath, JsonUtility.ToJson(layout, true));
                if (wasConfirmed) ConfirmSelectionInternal();
            }
            catch (Exception e) { Notify($"Erro ao salvar: {e.Message}"); }
        }

        private void LoadSavedEdits()
        {
            try
            {
                if (!File.Exists(SaveFilePath)) return;
                var layout = JsonUtility.FromJson<SavedEditorLayout>(File.ReadAllText(SaveFilePath));
                if (layout == null || layout.entries == null) return;
                foreach (var e in layout.entries)
                {
                    GameObject found = GameObject.Find(e.path);
                    if (found != null)
                    {
                        found.transform.position = e.pos;
                        found.transform.rotation = e.rot;
                        found.transform.localScale = e.scale;
                    }
                }
            }
            catch { }
        }

        private string GetHierarchyPath(Transform t)
        {
            string p = t.name;
            while (t.parent != null) { t = t.parent; p = t.name + "/" + p; }
            return p;
        }

        public void ImportSelectedObjFile()
        {
            if (RecifeRuntimeObjImporter.Instance == null) return;
            var files = RecifeRuntimeObjImporter.Instance.GetAvailableObjFiles();
            if (files.Count == 0) { Notify("Nenhum .OBJ encontrado. Ligue o Servidor Web :8088!"); return; }
            selectedObjFileIndex = selectedObjFileIndex % files.Count;

            Transform cam = Camera.main != null ? Camera.main.transform : transform;
            Vector3 spawnPos = hasValidHit ? lastHitPoint : (cam.position + cam.forward * 8.0f);
            spawnPos.y = Mathf.Max(0.15f, spawnPos.y);

            GameObject go = RecifeRuntimeObjImporter.Instance.ImportObjFile(files[selectedObjFileIndex], spawnPos);
            if (go != null) HandleImportedModel(go);
        }

        // =========================================================================
        // CONTROLES UNIFICADOS (QUEST TOUCH + XBOX ONE S + MOUSE & TECLADO)
        // =========================================================================

        private void HandleEditorInputs(Ray ray)
        {
            float dt = Time.deltaTime;
            bool triggerPressed = false;
            bool grabTogglePressed = false;
            bool nextToolPressed = false;
            bool prevToolPressed = false;
            float distDelta = 0f;
            float yawDelta = 0f;
            float scaleDelta = 0f;

            // 1. META QUEST TOUCH CONTROLLERS
            InputDevice rightHand = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            if (rightHand.isValid)
            {
                if (rightHand.TryGetFeatureValue(CommonUsages.trigger, out float trig))
                {
                    if (trig > 0.55f && !vrTriggerLatched) { vrTriggerLatched = true; triggerPressed = true; }
                    else if (trig < 0.25f) vrTriggerLatched = false;
                }

                if (rightHand.TryGetFeatureValue(CommonUsages.grip, out float grip))
                {
                    if (grip > 0.55f && !vrGripLatched) { vrGripLatched = true; grabTogglePressed = true; }
                    else if (grip < 0.25f) vrGripLatched = false;
                }

                if (rightHand.TryGetFeatureValue(CommonUsages.primaryButton, out bool btnA))
                {
                    if (btnA && !vrBtnALatched) { vrBtnALatched = true; nextToolPressed = true; }
                    else if (!btnA) vrBtnALatched = false;
                }

                if ((isHoldingWithLaser || isSelectionConfirmed) && rightHand.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 rAxis))
                {
                    if (Mathf.Abs(rAxis.y) > 0.12f) distDelta += rAxis.y;
                    if (Mathf.Abs(rAxis.x) > 0.12f) yawDelta += rAxis.x;
                }
            }

            InputDevice leftHand = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            if (leftHand.isValid)
            {
                if (leftHand.TryGetFeatureValue(CommonUsages.primaryButton, out bool btnX))
                {
                    if (btnX && !vrBtnXLatched) { vrBtnXLatched = true; ClearSelection(); Notify("Seleção limpa."); }
                    else if (!btnX) vrBtnXLatched = false;
                }

                // Gatilho Esquerdo / Grip Esquerdo no Quest = Escalar objeto selecionado
                if (isSelectionConfirmed || isHoldingWithLaser)
                {
                    if (leftHand.TryGetFeatureValue(CommonUsages.trigger, out float lTrig) && lTrig > 0.35f) scaleDelta += lTrig;
                    if (leftHand.TryGetFeatureValue(CommonUsages.grip, out float lGrip) && lGrip > 0.35f) scaleDelta -= lGrip;
                }
            }

            // 2. XBOX ONE S GAMEPAD
#if ENABLE_INPUT_SYSTEM
            var gp = Gamepad.current;
            if (gp != null)
            {
                float rt = gp.rightTrigger.ReadValue();
                if (rt > 0.55f && !gpTriggerLatched) { gpTriggerLatched = true; triggerPressed = true; }
                else if (rt < 0.25f) gpTriggerLatched = false;

                float lt = gp.leftTrigger.ReadValue();
                if (lt > 0.55f && !gpLeftTriggerLatched) { gpLeftTriggerLatched = true; ClearSelection(); Notify("Seleção limpa."); }
                else if (lt < 0.25f) gpLeftTriggerLatched = false;

                if (gp.xButton.wasPressedThisFrame) grabTogglePressed = true;

                if (gp.rightShoulder.wasPressedThisFrame && !gpRbLatched) { gpRbLatched = true; nextToolPressed = true; }
                else if (!gp.rightShoulder.isPressed) gpRbLatched = false;

                if (gp.leftShoulder.wasPressedThisFrame && !gpLbLatched) { gpLbLatched = true; prevToolPressed = true; }
                else if (!gp.leftShoulder.isPressed) gpLbLatched = false;

                if (isHoldingWithLaser || isSelectionConfirmed)
                {
                    Vector2 dpad = gp.dpad.ReadValue();
                    distDelta += dpad.y;
                    yawDelta += dpad.x;
                }
            }

            // 3. MOUSE & TECLADO
            var kb = Keyboard.current;
            var mouse = Mouse.current;

            if (mouse != null && mouse.leftButton.wasPressedThisFrame)
            {
                Vector2 mp = mouse.position.ReadValue();
                bool overEditorGui = (Cursor.lockState != CursorLockMode.Locked && mp.x < 335f && mp.y > Screen.height - 475f);
                if (!overEditorGui) triggerPressed = true;
            }

            if (mouse != null && (isHoldingWithLaser || isSelectionConfirmed))
            {
                float scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f)
                {
                    if (currentTool == EditorTool.Escalar) scaleDelta += Mathf.Sign(scroll) * 3.0f;
                    else distDelta += Mathf.Sign(scroll) * 3.5f;
                }
            }

            if (kb != null)
            {
                if (kb.gKey.wasPressedThisFrame) { currentTool = EditorTool.Varinha_Magica; Notify("Varinha Mágica"); }
                if (kb.enterKey.wasPressedThisFrame || kb.rKey.wasPressedThisFrame) grabTogglePressed = true;
                if (kb.tabKey.wasPressedThisFrame) nextToolPressed = true;
                if (kb.backspaceKey.wasPressedThisFrame || kb.xKey.wasPressedThisFrame) { ClearSelection(); Notify("Seleção limpa."); }
                if (kb.zKey.wasPressedThisFrame && kb.leftCtrlKey.isPressed) UndoLastTransform();

                if (isHoldingWithLaser || isSelectionConfirmed)
                {
                    if (kb.jKey.isPressed) yawDelta -= 1f;
                    if (kb.lKey.isPressed) yawDelta += 1f;
                    if (kb.iKey.isPressed) distDelta += 1f;
                    if (kb.kKey.isPressed) distDelta -= 1f;
                    if (kb.equalsKey.isPressed || kb.numpadPlusKey.isPressed) scaleDelta += 1f;
                    if (kb.minusKey.isPressed || kb.numpadMinusKey.isPressed) scaleDelta -= 1f;
                }
            }
#endif

            // Troca de ferramenta
            if (nextToolPressed)
            {
                currentTool = (EditorTool)(((int)currentTool + 1) % 7);
                Notify($"Ferramenta: {GetToolDisplayName(currentTool)}");
            }
            else if (prevToolPressed)
            {
                currentTool = (EditorTool)(((int)currentTool + 6) % 7);
                Notify($"Ferramenta: {GetToolDisplayName(currentTool)}");
            }

            // Botão AGARRAR / SOLTAR (Grip no Quest, X no Xbox, Enter/R no Teclado)
            if (grabTogglePressed)
            {
                if (isHoldingWithLaser) StopHoldingAndSave();
                else ConfirmAndGrabSelection(ray);
            }

            // Botão GATILHO / CLIQUE ESQUERDO
            if (triggerPressed && !gizmoConsumedPointer)
            {
                if (isHoldingWithLaser)
                {
                    StopHoldingAndSave();
                }
                else if (currentTool == EditorTool.Textura_Shader)
                {
                    if (selectedObjects.Count == 0 && hasValidHit && hoveredObject != null) MagicWandSelect(hoveredObject);
                    ApplyShaderPreset(currentShaderPresetIndex + 1);
                }
                else if (currentTool == EditorTool.Importar_3D)
                {
                    ImportSelectedObjFile();
                }
                else
                {
                    TriggerSelectAtPointer(ray);
                }
            }

            // Ajustes em tempo real no objeto agarrado / confirmado (Distância no laser, Rotação, Escala)
            if (selectionPivot != null && (isHoldingWithLaser || isSelectionConfirmed))
            {
                if (isHoldingWithLaser && Mathf.Abs(distDelta) > 0.01f)
                {
                    holdDistance = Mathf.Clamp(holdDistance + distDelta * moveStepSpeed * dt, 2.5f, 220f);
                }
                else if (!isHoldingWithLaser && currentTool == EditorTool.Escalar && Mathf.Abs(distDelta) > 0.01f)
                {
                    scaleDelta += distDelta;
                }

                if (Mathf.Abs(yawDelta) > 0.01f)
                {
                    selectionPivot.transform.Rotate(Vector3.up, yawDelta * rotateStepSpeed * dt, Space.World);
                }

                if (Mathf.Abs(scaleDelta) > 0.01f)
                {
                    float factor = 1f + scaleDelta * scaleStepSpeed * dt;
                    float clamped = Mathf.Clamp(selectionPivot.transform.localScale.x * factor, 0.1f, 8.0f);
                    selectionPivot.transform.localScale = Vector3.one * clamped;
                }
            }
        }

        private string GetToolDisplayName(EditorTool t) => t switch
        {
            EditorTool.Varinha_Magica => "1. Varinha Mágica (Grupo)",
            EditorTool.Selecionar_Peca => "2. Selecionar Peça-a-Peça",
            EditorTool.Mover_No_Laser => "3. Agarrar & Mover no Laser",
            EditorTool.Rotacionar => "4. Rotacionar",
            EditorTool.Escalar => "5. Mudar Tamanho (Escala)",
            EditorTool.Textura_Shader => "6. Textura & Shader",
            EditorTool.Importar_3D => "7. Importar Asset 3D (.OBJ)",
            _ => t.ToString()
        };

        // =========================================================================
        // HUD 3D NO VR & PAINEL INTERATIVO NO DESKTOP
        // =========================================================================

        private void UpdateVrEditorHud()
        {
            if (vrEditorHudRoot == null || vrEditorHudText == null) return;
            bool showVrPanel = UnityEngine.XR.XRSettings.isDeviceActive;
            vrEditorHudRoot.SetActive(showVrPanel);
            if (!showVrPanel) return;

            Transform cam = Camera.main != null ? Camera.main.transform : transform;
            Vector3 targetPos = cam.position + cam.forward * 1.45f - cam.up * 0.44f;
            vrEditorHudRoot.transform.position = Vector3.Lerp(vrEditorHudRoot.transform.position, targetPos, Time.deltaTime * 6f);
            vrEditorHudRoot.transform.rotation = Quaternion.LookRotation(vrEditorHudRoot.transform.position - cam.position, Vector3.up);

            Vector3 sz = selectionBounds.size;
            string statusLine;
            if (isHoldingWithLaser)
                statusLine = $"[MOVENDO NO LASER] {selectedObjects.Count} peças | Dist: {holdDistance:F1}m | {sz.x:F1}x{sz.y:F1}x{sz.z:F1}m";
            else if (selectedObjects.Count > 0)
                statusLine = $"[SELECIONADO] {selectedObjects.Count} peças ({sz.x:F1}x{sz.y:F1}x{sz.z:F1}m) → Aperte GRIP/X p/ MOVER!";
            else
                statusLine = hasValidHit && hoveredObject != null ? $"Mira: {hoveredObject.name} (Gatilho p/ Selecionar)" : "Aponte para um objeto (ponte, mureta, prédio)";

            string notif = (Time.time < notificationExpireTime) ? $"\n>> {editorNotification}" : "";

            vrEditorHudText.text =
                $"MODO EDITOR CREATIVE — {GetToolDisplayName(currentTool)}\n" +
                $"{statusLine}{notif}\n" +
                "[Gatilho] Selecionar/Soltar | [Grip/X] Agarrar e Mover | [Analógico Dir] Distância/Girar | [A] Ferramenta";
        }

        void OnGUI()
        {
            if (!isEditorActive || UnityEngine.XR.XRSettings.isDeviceActive) return;
            if (playerController != null && !playerController.isGameActive) return;

            // Mira central estilo Minecraft quando o cursor está travado (F2)
            if (Cursor.lockState == CursorLockMode.Locked)
            {
                float cx = Screen.width * 0.5f, cy = Screen.height * 0.5f;
                GUI.color = hasValidHit ? Color.yellow : Color.white;
                GUI.DrawTexture(new Rect(cx - 8, cy - 1, 16, 2), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(cx - 1, cy - 8, 2, 16), Texture2D.whiteTexture);
                GUI.color = Color.white;
            }

            GUI.Box(new Rect(14, 14, 320, 460), "MODO EDITOR CREATIVE (ESTILO MINECRAFT)");

            float y = 40;
            GUI.Label(new Rect(24, y, 300, 22), $"Ferramenta: {GetToolDisplayName(currentTool)}"); y += 24;

            string[] shortTools = new string[] { "Varinha", "Peça", "Mover", "Girar", "Escala", "Shader", "Imp 3D" };
            for (int i = 0; i < shortTools.Length; i++)
            {
                float bx = 24 + (i % 4) * 75;
                float by = y + (i / 4) * 28;
                GUI.color = ((int)currentTool == i) ? Color.yellow : Color.white;
                if (GUI.Button(new Rect(bx, by, 71, 24), shortTools[i])) currentTool = (EditorTool)i;
            }
            GUI.color = Color.white;
            y += 62;

            Vector3 sz = selectionBounds.size;
            string hoverStr = hasValidHit && hoveredObject != null ? hoveredObject.name : "-";
            GUI.Label(new Rect(24, y, 300, 20), $"Mira: {hoverStr}"); y += 20;
            GUI.Label(new Rect(24, y, 300, 20), $"Selecionados: {selectedObjects.Count} peças ({selectionSummaryName})"); y += 20;
            GUI.Label(new Rect(24, y, 300, 20), $"Magnitude: {sz.x:F1}m (L) x {sz.y:F1}m (A) x {sz.z:F1}m (P)"); y += 26;

            // Botão principal: AGARRAR E MOVER NO LASER / SOLTAR E SALVAR
            if (!isHoldingWithLaser)
            {
                GUI.color = selectedObjects.Count > 0 ? Color.green : Color.gray;
                if (GUI.Button(new Rect(24, y, 195, 30), "AGARRAR E MOVER (ENTER)") && selectedObjects.Count > 0)
                    ConfirmAndGrabSelection(GetPointerRay());
                GUI.color = Color.white;
                if (GUI.Button(new Rect(224, y, 96, 30), "Limpar")) ClearSelection();
            }
            else
            {
                GUI.color = Color.cyan;
                if (GUI.Button(new Rect(24, y, 195, 30), "SOLTAR E SALVAR (ENTER)")) StopHoldingAndSave();
                GUI.color = Color.white;
                if (GUI.Button(new Rect(224, y, 96, 30), "Cancelar")) ClearSelection();
            }
            y += 36;

            if (isSelectionConfirmed && selectionPivot != null)
            {
                if (GUI.Button(new Rect(24, y, 70, 24), "Girar -15°")) selectionPivot.transform.Rotate(0f, -15f, 0f, Space.World);
                if (GUI.Button(new Rect(98, y, 70, 24), "Girar +15°")) selectionPivot.transform.Rotate(0f, 15f, 0f, Space.World);
                if (GUI.Button(new Rect(172, y, 72, 24), "Tam -10%")) selectionPivot.transform.localScale *= 0.9f;
                if (GUI.Button(new Rect(248, y, 72, 24), "Tam +10%")) selectionPivot.transform.localScale *= 1.1f;
                y += 30;

                if (GUI.Button(new Rect(24, y, 94, 24), "Duplicar")) DuplicateSelected();
                if (GUI.Button(new Rect(122, y, 94, 24), "Desfazer")) UndoLastTransform();
                if (GUI.Button(new Rect(220, y, 100, 24), "Deletar")) DeleteSelected();
                y += 30;
            }

            GUI.Label(new Rect(24, y, 300, 20), $"Shader/Textura: {shaderPresetNames[currentShaderPresetIndex]}"); y += 22;
            if (GUI.Button(new Rect(24, y, 145, 24), "< Shader Anterior")) ApplyShaderPreset(currentShaderPresetIndex - 1);
            if (GUI.Button(new Rect(175, y, 145, 24), "Próximo Shader >")) ApplyShaderPreset(currentShaderPresetIndex + 1);
            y += 32;

            if (RecifeRuntimeObjImporter.Instance != null)
            {
                var files = RecifeRuntimeObjImporter.Instance.GetAvailableObjFiles();
                string fileLabel = files.Count > 0 ? Path.GetFileName(files[selectedObjFileIndex % files.Count]) : "(nenhum .obj)";
                GUI.Label(new Rect(24, y, 300, 20), $"Asset 3D (.OBJ): {fileLabel}"); y += 22;
                if (GUI.Button(new Rect(24, y, 145, 24), "Importar .OBJ")) ImportSelectedObjFile();
                if (GUI.Button(new Rect(175, y, 145, 24), files.Count > 1 ? "Próximo .OBJ" : "Recarregar"))
                    if (files.Count > 0) selectedObjFileIndex = (selectedObjFileIndex + 1) % files.Count;
                y += 28;

                string srvBtn = RecifeRuntimeObjImporter.Instance.isServerRunning
                    ? $"Parar Upload Web ({RecifeRuntimeObjImporter.Instance.localIpAddress}:8088)"
                    : "Ligar Servidor Upload 3D (Wi-Fi :8088)";
                if (GUI.Button(new Rect(24, y, 296, 26), srvBtn))
                    RecifeRuntimeObjImporter.Instance.ToggleUploadServer();
                y += 30;
            }

            if (Time.time < notificationExpireTime)
            {
                GUI.color = Color.yellow;
                GUI.Label(new Rect(24, y, 300, 40), editorNotification);
                GUI.color = Color.white;
            }
        }
    }
}
