using UnityEngine;

namespace RecifeVR
{
    /// <summary>
    /// Componente de Banco de Dados Cadastral e Arquitetônico 1:1 anexado a cada Edifício individual da Ilha do Recife.
    /// Reúne os dados oficiais cruzados:
    /// - Base LiDAR 3D da Prefeitura do Recife (ESIG / MDS / MDE / Quadra / Lote)
    /// - Cadastro Imobiliário IPTU 2026 da Prefeitura do Recife (Área construída, Ano, Pavimentos, Uso)
    /// - Malha OpenStreetMap (Polígono 1:1 em metros, Endereço e Pontos de Interesse)
    /// </summary>
    [DisallowMultipleComponent]
    public class RecifeBuildingMetadata : MonoBehaviour
    {
        [Header("1. Identificação Oficial (Prefeitura / OSM)")]
        public int buildingIndex;
        public long osmId;
        public string buildingName;
        public string streetName;
        public string houseNumber;
        public int quadraOficial;
        public int loteOficial;

        [Header("2. Posição e Dimensões Reais 1:1 (Metros do Marco Zero)")]
        public Vector2 centerMarcoZeroMeters;
        public float distanceFromMarcoZeroM;
        public float widthMeters;
        public float depthMeters;
        public float footprintAreaM2;

        [Header("3. Gabarito e Alturas Reais (LiDAR MDS Prefeitura)")]
        public float heightMainMeters;
        public float heightMaxDomeOrTowerMeters;
        public int estimatedFloors;
        public bool hasDomesOrTowers;

        [Header("4. Dados Cadastrais (IPTU 2026 / Patrimônio ZEPH-09)")]
        public string yearBuilt;
        public float iptuBuiltAreaM2;
        public string iptuBuildingType;
        public string architecturalStyle;
        public string[] poisInside;

        [Header("5. Paleta Arquitetônica e Texturização (Editável por Edifício)")]
        public Color facadeColor = new Color(0.88f, 0.78f, 0.58f);
        public Color trimColor = new Color(0.96f, 0.96f, 0.94f);
        public Color roofColor = new Color(0.54f, 0.27f, 0.18f);
        public Material customOverrideMaterial;

        [Header("6. Geometria Base 1:1 (Vértices XZ em Metros)")]
        public Vector2[] footprintVerticesXZ;

        public string GetFormattedTitle()
        {
            string addr = string.IsNullOrEmpty(houseNumber) || houseNumber == "s/n"
                ? streetName
                : $"{streetName}, nº {houseNumber}";
            if (!string.IsNullOrEmpty(buildingName))
                return $"{buildingName} ({addr})";
            return $"Edifício {addr}";
        }

        public string GetDatabaseSummary()
        {
            string qStr = quadraOficial > 0 ? $"Quadra {quadraOficial}" : "S/Quadra";
            string lStr = loteOficial > 0 ? $"Lote {loteOficial}" : "";
            string areaIptu = iptuBuiltAreaM2 > 0 ? $"{iptuBuiltAreaM2:F1} m² (IPTU)" : $"{footprintAreaM2:F1} m² (Projeção)";
            return $"[{qStr} {lStr}] Altura LiDAR: {heightMaxDomeOrTowerMeters:F1}m ({estimatedFloors} pav.) | Dim: {widthMeters:F0}x{depthMeters:F0}m | Área: {areaIptu} | Ano: {yearBuilt} | Estilo: {architecturalStyle}";
        }
    }
}

