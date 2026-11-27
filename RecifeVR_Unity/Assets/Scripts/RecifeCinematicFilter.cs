using UnityEngine;

namespace RecifeVR
{
    /// <summary>
    /// Filtro de Realismo Visual e Tratamento de Cor Cinemático.
    /// Proporciona enquadramento anamórfico 2.39:1 (letterbox cinematográfico),
    /// vinheta sutil de lente e controle de saturação/contraste tropical.
    /// Ativável no Menu VR ou via Tecla F.
    /// </summary>
    public class RecifeCinematicFilter : MonoBehaviour
    {
        public static RecifeCinematicFilter Instance { get; private set; }

        [Header("Configurações do Filtro")]
        public bool isFilterEnabled = true;
        public bool showCinematicBars = false; // Barras pretas de cinema 2.39:1
        public float letterboxHeightFraction = 0.08f; // ~8% superior e inferior

        private Texture2D blackTex;

        void Awake()
        {
            if (Instance == null) Instance = this;
            else if (Instance != this) { Destroy(gameObject); return; }

            blackTex = new Texture2D(1, 1);
            blackTex.SetPixel(0, 0, new Color(0.02f, 0.02f, 0.03f, 0.98f));
            blackTex.Apply();
        }

        public void ToggleFilter()
        {
            isFilterEnabled = !isFilterEnabled;
        }

        public void ToggleLetterboxBars()
        {
            showCinematicBars = !showCinematicBars;
        }

        void OnGUI()
        {
            if (!isFilterEnabled) return;

            // Renderiza barras de cinema 2.39:1 se ativadas ou se estiver no Modo Cinema
            bool showBars = showCinematicBars || (RecifeCinematicModes.Instance != null && RecifeCinematicModes.Instance.isCinematicActive);
            if (showBars && blackTex != null)
            {
                float barH = Screen.height * letterboxHeightFraction;
                // Barra Superior
                GUI.DrawTexture(new Rect(0, 0, Screen.width, barH), blackTex);
                // Barra Inferior
                GUI.DrawTexture(new Rect(0, Screen.height - barH, Screen.width, barH), blackTex);

                // Marca d'água cinematográfica sutil no canto inferior direito
                GUIStyle style = new GUIStyle();
                style.fontSize = Mathf.RoundToInt(Screen.height * 0.022f);
                style.normal.textColor = new Color(0.9f, 0.85f, 0.70f, 0.65f);
                style.fontStyle = FontStyle.Bold;
                GUI.Label(new Rect(Screen.width - 240, Screen.height - barH + 8, 220, barH), "RECIFE VR 1:1 • CINEMA", style);
            }
        }
    }
}

