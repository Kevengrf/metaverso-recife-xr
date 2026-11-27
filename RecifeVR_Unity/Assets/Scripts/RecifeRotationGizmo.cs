using UnityEngine;

namespace RecifeVR
{
    /// <summary>
    /// Gizmo de Rotação 3D em Runtime idêntico ao do Unity Editor:
    /// - Anel Vermelho (Eixo X), Anel Verde (Eixo Y), Anel Azul (Eixo Z) e Anel Branco externo (billboard).
    /// - Interação direta com Mouse ou Laser VR: passe por cima de um anel (acende amarelo),
    ///   segure o Clique Esquerdo / Gatilho e arraste para girar exatamente naquele eixo!
    /// </summary>
    public class RecifeRotationGizmo : MonoBehaviour
    {
        public enum Axis { None = -1, X = 0, Y = 1, Z = 2 }

        private const int RING_SEGMENTS = 64;

        private GameObject gizmoRoot;
        private LineRenderer ringX;
        private LineRenderer ringY;
        private LineRenderer ringZ;
        private LineRenderer ringOuter;

        private readonly Color colX = new Color(0.95f, 0.22f, 0.22f, 0.95f); // Vermelho (X)
        private readonly Color colY = new Color(0.22f, 0.92f, 0.30f, 0.95f); // Verde (Y)
        private readonly Color colZ = new Color(0.24f, 0.52f, 1.00f, 0.95f); // Azul (Z)
        private readonly Color colHover = new Color(1.00f, 0.92f, 0.20f, 1.00f); // Amarelo ativo
        private readonly Color colOuter = new Color(0.92f, 0.92f, 0.92f, 0.55f); // Branco externo

        private float currentRadius = 8f;
        public Axis hoveredAxis { get; private set; } = Axis.None;
        public Axis draggingAxis { get; private set; } = Axis.None;
        public bool IsDragging => draggingAxis != Axis.None;
        public float LastDragAngleDeg { get; private set; } = 0f;

        private Vector3 dragAxisWorld;
        private Vector3 dragStartDir;
        private Quaternion dragStartTargetRot;
        private Transform activeTarget;

        void Awake()
        {
            BuildRings();
            SetVisible(false);
        }

        void OnDestroy()
        {
            if (gizmoRoot != null) Destroy(gizmoRoot);
        }

        private void BuildRings()
        {
            gizmoRoot = new GameObject("Editor_UnityStyle_Rotation_Gizmo");
            gizmoRoot.transform.SetParent(null);

            Shader unlit = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Standard");

            ringX = CreateRing("Gizmo_Ring_X_Red", unlit, colX);
            ringY = CreateRing("Gizmo_Ring_Y_Green", unlit, colY);
            ringZ = CreateRing("Gizmo_Ring_Z_Blue", unlit, colZ);
            ringOuter = CreateRing("Gizmo_Ring_Outer_White", unlit, colOuter);
        }

        private LineRenderer CreateRing(string name, Shader shader, Color color)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(gizmoRoot.transform, false);
            LineRenderer lr = go.AddComponent<LineRenderer>();
            lr.loop = true;
            lr.useWorldSpace = true;
            lr.positionCount = RING_SEGMENTS;
            lr.material = new Material(shader) { color = color };
            return lr;
        }

        public void SetVisible(bool visible)
        {
            if (gizmoRoot != null && gizmoRoot.activeSelf != visible)
                gizmoRoot.SetActive(visible);
            if (!visible)
            {
                hoveredAxis = Axis.None;
                draggingAxis = Axis.None;
            }
        }

        /// <summary>
        /// Atualiza posição, raio e interação do Gizmo de Rotação a cada frame.
        /// Retorna true se o gizmo estiver sendo arrastado ou se o ponteiro estiver sobre um anel.
        /// </summary>
        public bool UpdateGizmo(Transform target, Bounds targetBounds, Ray pointerRay, bool pointerDown, bool pointerHeld, bool pointerUp)
        {
            if (target == null)
            {
                SetVisible(false);
                return false;
            }

            activeTarget = target;
            SetVisible(true);

            Vector3 center = target.position;
            float baseRadius = Mathf.Max(targetBounds.extents.magnitude * 0.92f, 2.2f);
            currentRadius = Mathf.Clamp(baseRadius, 2.2f, 65f);

            float lineWidth = Mathf.Clamp(currentRadius * 0.022f, 0.05f, 0.45f);
            UpdateRingGeometry(center, currentRadius, lineWidth);

            // Se está arrastando um anel, calcula a rotação exata no plano daquele eixo
            if (draggingAxis != Axis.None)
            {
                if (pointerUp || !pointerHeld)
                {
                    draggingAxis = Axis.None;
                    LastDragAngleDeg = 0f;
                    UpdateRingColors();
                    return false;
                }

                Plane axisPlane = new Plane(dragAxisWorld, center);
                if (axisPlane.Raycast(pointerRay, out float enter))
                {
                    Vector3 hitPt = pointerRay.GetPoint(enter);
                    Vector3 currDir = (hitPt - center);
                    if (currDir.sqrMagnitude > 0.0001f)
                    {
                        currDir.Normalize();
                        float signedAngle = Vector3.SignedAngle(dragStartDir, currDir, dragAxisWorld);
                        LastDragAngleDeg = signedAngle;
                        activeTarget.rotation = Quaternion.AngleAxis(signedAngle, dragAxisWorld) * dragStartTargetRot;
                    }
                }
                UpdateRingColors();
                return true;
            }

            // Detecta qual anel está sob a mira do mouse/laser (Hit-Test preciso nos 3 planos)
            hoveredAxis = PickAxisRing(pointerRay, center, currentRadius);
            UpdateRingColors();

            if (hoveredAxis != Axis.None && pointerDown)
            {
                draggingAxis = hoveredAxis;
                dragAxisWorld = GetAxisVector(draggingAxis);
                dragStartTargetRot = activeTarget.rotation;
                LastDragAngleDeg = 0f;

                Plane axisPlane = new Plane(dragAxisWorld, center);
                if (axisPlane.Raycast(pointerRay, out float enter))
                {
                    Vector3 hitPt = pointerRay.GetPoint(enter);
                    dragStartDir = (hitPt - center).normalized;
                }
                else
                {
                    dragStartDir = Vector3.Cross(dragAxisWorld, Vector3.up).normalized;
                    if (dragStartDir.sqrMagnitude < 0.01f) dragStartDir = Vector3.right;
                }
                UpdateRingColors();
                return true;
            }

            return hoveredAxis != Axis.None;
        }

        private Axis PickAxisRing(Ray ray, Vector3 center, float radius)
        {
            float tolerance = Mathf.Clamp(radius * 0.14f, 0.35f, 4.5f);
            Axis best = Axis.None;
            float bestErr = tolerance;

            for (int a = 0; a < 3; a++)
            {
                Vector3 axisVec = GetAxisVector((Axis)a);
                Plane p = new Plane(axisVec, center);
                if (p.Raycast(ray, out float enter) && enter > 0.1f)
                {
                    Vector3 hitPt = ray.GetPoint(enter);
                    float distFromCenter = Vector3.Distance(hitPt, center);
                    float err = Mathf.Abs(distFromCenter - radius);
                    if (err < bestErr)
                    {
                        bestErr = err;
                        best = (Axis)a;
                    }
                }
            }
            return best;
        }

        private Vector3 GetAxisVector(Axis a) => a switch
        {
            Axis.X => Vector3.right,
            Axis.Y => Vector3.up,
            Axis.Z => Vector3.forward,
            _ => Vector3.up
        };

        private void UpdateRingGeometry(Vector3 center, float radius, float width)
        {
            DrawCircle(ringX, center, Vector3.right, radius, width);
            DrawCircle(ringY, center, Vector3.up, radius, width);
            DrawCircle(ringZ, center, Vector3.forward, radius, width);

            // Anel branco externo sempre voltado para a câmera (igual ao Unity!)
            Camera cam = Camera.main;
            Vector3 toCam = (cam != null) ? (cam.transform.position - center).normalized : Vector3.back;
            if (toCam.sqrMagnitude < 0.001f) toCam = Vector3.back;
            DrawCircle(ringOuter, center, toCam, radius * 1.12f, width * 0.85f);
        }

        private void DrawCircle(LineRenderer lr, Vector3 center, Vector3 normal, float radius, float width)
        {
            if (lr == null) return;
            lr.startWidth = width;
            lr.endWidth = width;

            Vector3 tangent = Vector3.Cross(normal, Vector3.up);
            if (tangent.sqrMagnitude < 0.001f) tangent = Vector3.Cross(normal, Vector3.right);
            tangent.Normalize();
            Vector3 bitangent = Vector3.Cross(normal, tangent).normalized;

            for (int i = 0; i < RING_SEGMENTS; i++)
            {
                float ang = (i / (float)RING_SEGMENTS) * Mathf.PI * 2f;
                Vector3 pt = center + (tangent * Mathf.Cos(ang) + bitangent * Mathf.Sin(ang)) * radius;
                lr.SetPosition(i, pt);
            }
        }

        private void UpdateRingColors()
        {
            Axis active = draggingAxis != Axis.None ? draggingAxis : hoveredAxis;
            if (ringX != null) ringX.material.color = (active == Axis.X) ? colHover : colX;
            if (ringY != null) ringY.material.color = (active == Axis.Y) ? colHover : colY;
            if (ringZ != null) ringZ.material.color = (active == Axis.Z) ? colHover : colZ;
        }
    }
}
