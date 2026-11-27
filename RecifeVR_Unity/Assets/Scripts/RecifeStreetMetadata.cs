using UnityEngine;

namespace RecifeVR
{
    /// <summary>
    /// Componente de Banco de Dados Viário anexado a cada Rua, Avenida, Cais, Praça ou Ponte da Ilha do Recife.
    /// </summary>
    [DisallowMultipleComponent]
    public class RecifeStreetMetadata : MonoBehaviour
    {
        [Header("Dados Oficiais do Logradouro (Prefeitura do Recife / OSM)")]
        public string streetName;
        public string highwayType;
        public string surfaceType;
        public int lanes;
        public float widthMeters;
        public float totalLengthMeters;
        public int segmentCount;
    }
}

