using UnityEngine;

namespace RecifeVR
{
    /// <summary>
    /// Controla automaticamente a abertura noturna dos bares da Rua da Moeda (Lado A):
    /// - De 17:00 até 03:00 AM: bares abertos (mesas, cadeiras e clientes sentados na rua e nas calçadas).
    /// - De 03:00 AM até 16:59: rua tranquila e vazia de dia (apenas chão de pedra, bolas de cimento, bancos, árvores e Chico Science).
    /// </summary>
    public class RecifeRuaDaMoedaSchedule : MonoBehaviour
    {
        public GameObject nightBarsContainer;
        private bool lastOpenState = true;
        private bool initialized = false;

        public static bool IsMoedaBarTime()
        {
            var sun = RecifeSunSkyController.Instance ?? FindFirstObjectByType<RecifeSunSkyController>();
            if (sun == null) return true;
            float h = sun.timeOfDay;
            return (h >= 17.0f || h < 3.0f);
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
            if (nightBarsContainer == null) return;
            bool open = IsMoedaBarTime();
            if (!force && initialized && open == lastOpenState) return;
            initialized = true;
            lastOpenState = open;
            nightBarsContainer.SetActive(open);
        }
    }
}
