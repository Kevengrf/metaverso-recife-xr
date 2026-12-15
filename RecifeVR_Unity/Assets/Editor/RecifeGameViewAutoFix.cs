using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace RecifeVR.Editor
{
    /// <summary>
    /// Corrige automaticamente o zoom exagerado (ex: 2.4x) na aba Game do Unity Editor
    /// e dá foco imediato na janela Game ao entrar em Play Mode para que cliques e teclas
    /// funcionem na hora no Menu Principal do Metaverso Recife 1:1.
    /// </summary>
    [InitializeOnLoad]
    public static class RecifeGameViewAutoFix
    {
        static RecifeGameViewAutoFix()
        {
            EditorApplication.delayCall += () => NormalizeAllGameViews(false);
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode)
            {
                // Aplica colisores sólidos nas malhas BakedMesh_* de bancos, mesas, cadeiras, troncos, postes e clientes
                // ANTES do StaticBatching do Unity unificar os MeshFilters ao iniciar o Play Mode!
                try { RecifeSolidWorldColliders.EnsureSceneFurnitureColliders(); }
                catch (Exception ex) { Debug.LogWarning("[RecifeVR] Aviso ao preparar colisores do mobiliario: " + ex.Message); }
            }

            if (state == PlayModeStateChange.ExitingEditMode || state == PlayModeStateChange.EnteredPlayMode)
            {
                bool focusWindow = (state == PlayModeStateChange.EnteredPlayMode);
                NormalizeAllGameViews(focusWindow);
                EditorApplication.delayCall += () => NormalizeAllGameViews(focusWindow);
            }
        }

        [MenuItem("RecifeVR 1:1/Ajustar Zoom da Aba Game (1x)")]
        public static void NormalizeGameViewsMenu()
        {
            NormalizeAllGameViews(true);
        }

        private static void NormalizeAllGameViews(bool focusGameView)
        {
            try
            {
                Type gvType = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.GameView");
                if (gvType == null) return;

                UnityEngine.Object[] views = Resources.FindObjectsOfTypeAll(gvType);
                if (views == null || views.Length == 0) return;

                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                FieldInfo defaultScaleField = gvType.GetField("m_defaultScale", flags);
                PropertyInfo minScaleProp = gvType.GetProperty("minScale", flags);
                MethodInfo snapZoomMethod = gvType.GetMethod("SnapZoom", flags, null, new[] { typeof(float) }, null);
                FieldInfo zoomAreaField = gvType.GetField("m_ZoomArea", flags);

                foreach (UnityEngine.Object obj in views)
                {
                    EditorWindow win = obj as EditorWindow;
                    if (win == null) continue;

                    float targetScale = 1f;
                    if (minScaleProp != null)
                    {
                        float minS = Convert.ToSingle(minScaleProp.GetValue(win, null));
                        if (minS > 0.05f && minS < targetScale) targetScale = minS;
                    }
                    else if (defaultScaleField != null)
                    {
                        float defS = Convert.ToSingle(defaultScaleField.GetValue(win));
                        if (defS > 0.05f && defS <= 1f) targetScale = defS;
                    }

                    if (snapZoomMethod != null)
                    {
                        snapZoomMethod.Invoke(win, new object[] { targetScale });
                    }

                    if (zoomAreaField != null)
                    {
                        object zoomArea = zoomAreaField.GetValue(win);
                        if (zoomArea != null)
                        {
                            Type zaType = zoomArea.GetType();
                            FieldInfo scaleField = zaType.GetField("m_Scale", flags);
                            FieldInfo transField = zaType.GetField("m_Translation", flags);
                            FieldInfo drawAreaField = zaType.GetField("m_DrawArea", flags);

                            if (scaleField != null)
                            {
                                Vector2 curScale = (Vector2)scaleField.GetValue(zoomArea);
                                if (curScale.x > 1.05f || curScale.y > 1.05f)
                                {
                                    scaleField.SetValue(zoomArea, new Vector2(targetScale, targetScale));
                                    if (transField != null && drawAreaField != null)
                                    {
                                        Rect drawArea = (Rect)drawAreaField.GetValue(zoomArea);
                                        transField.SetValue(zoomArea, new Vector2(drawArea.width * 0.5f, drawArea.height * 0.5f));
                                    }
                                }
                            }
                        }
                    }

                    if (focusGameView)
                    {
                        win.Focus();
                    }
                    win.Repaint();
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[RecifeVR] Aviso ao ajustar escala da GameView: " + e.Message);
            }
        }
    }
}
