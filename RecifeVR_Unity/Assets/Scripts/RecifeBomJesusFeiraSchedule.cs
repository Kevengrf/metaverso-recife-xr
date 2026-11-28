using UnityEngine;

namespace RecifeVR
{
    /// <summary>
    /// Controla automaticamente a tradicional Feirinha do Bom Jesus (Domingos, 10:00 às 19:00):
    /// barraquinhas vermelhas de artesanato, cerâmica, renda e quitutes pernambucanos no calçadão da Rua do Bom Jesus.
    /// </summary>
    public class RecifeBomJesusFeiraSchedule : MonoBehaviour
    {
        public GameObject feiraContainer;
        private bool lastState = false;
        private bool initialized = false;

        public static bool IsFeirinhaBomJesusOpen()
        {
            var sun = RecifeSunSkyController.Instance ?? FindFirstObjectByType<RecifeSunSkyController>();
            if (sun == null) return false;
            return sun.dayOfWeekIndex == 0 && sun.timeOfDay >= 10.0f && sun.timeOfDay <= 19.0f;
        }

        void Start()
        {
            ApplyState(force: true);
        }

        void Update()
        {
            ApplyState(force: false);
        }

        public void ApplyState(bool force)
        {
            if (feiraContainer == null) return;
            bool open = IsFeirinhaBomJesusOpen();
            if (!force && initialized && open == lastState) return;
            initialized = true;
            lastState = open;
            feiraContainer.SetActive(open);
        }
    }
}
