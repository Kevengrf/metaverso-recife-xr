using UnityEngine;

namespace RecifeVR
{
    /// <summary>
    /// Física e animação de flutuação suave do Barquinho / Catamarã de Travessia do Marco Zero para o Parque das Esculturas.
    /// </summary>
    public class RecifeBoatFloating : MonoBehaviour
    {
        public float heaveAmplitude = 0.09f;
        public float heaveFrequency = 1.1f;
        public float rollAmplitude = 2.4f;
        public float rollFrequency = 0.85f;
        public float pitchAmplitude = 1.6f;
        public float pitchFrequency = 1.3f;

        private Vector3 startPos;
        private Quaternion startRot;

        void Start()
        {
            startPos = transform.position;
            startRot = transform.rotation;
        }

        void Update()
        {
            float t = Time.time;
            float dy = Mathf.Sin(t * heaveFrequency) * heaveAmplitude;
            float roll = Mathf.Sin(t * rollFrequency) * rollAmplitude;
            float pitch = Mathf.Cos(t * pitchFrequency) * pitchAmplitude;

            transform.position = startPos + new Vector3(0f, dy, 0f);
            transform.rotation = startRot * Quaternion.Euler(pitch, 0f, roll);
        }
    }
}

