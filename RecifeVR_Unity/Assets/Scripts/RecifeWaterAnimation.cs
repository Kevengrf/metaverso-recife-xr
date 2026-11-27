using UnityEngine;

namespace RecifeVR
{
    /// <summary>
    /// Animação de fluxo contínuo + ondulação Normal Map das águas estuarinas do Rio Capibaribe e Oceano no Marco Zero.
    /// </summary>
    public class RecifeWaterAnimation : MonoBehaviour
    {
        public Vector2 flowSpeed = new Vector2(0.022f, 0.012f);
        public Vector2 secondaryNormalSpeed = new Vector2(-0.015f, 0.019f);
        public float waveHeight = 0.055f;
        public float waveSpeed = 1.35f;

        private Renderer rend;
        private Vector2 currentOffset = Vector2.zero;
        private Vector2 normalOffset = Vector2.zero;
        private Vector3 initialPosition;

        void Start()
        {
            rend = GetComponent<Renderer>();
            initialPosition = transform.position;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            currentOffset += flowSpeed * dt;
            normalOffset += secondaryNormalSpeed * dt;

            if (rend != null && rend.material != null)
            {
                Material m = rend.material;
                m.mainTextureOffset = currentOffset;
                if (m.HasProperty("_BumpMap"))
                {
                    m.SetTextureOffset("_BumpMap", normalOffset);
                }
            }

            float yOffset = Mathf.Sin(Time.time * waveSpeed) * waveHeight;
            transform.position = initialPosition + new Vector3(0f, yOffset, 0f);
        }
    }
}
