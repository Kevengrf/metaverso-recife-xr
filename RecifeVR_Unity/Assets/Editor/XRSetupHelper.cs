using UnityEngine;
using UnityEditor;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEditor.XR.OpenXR.Features;
using System.IO;

namespace RecifeVR.Editor
{
    public static class XRSetupHelper
    {
        public const string k_SettingsKey = "com.unity.xr.management.xrgeneralsettings";

        [MenuItem("RecifeVR 1:1/Configurar OpenXR para Meta Quest")]
        public static void ConfigureOpenXRForQuest()
        {
            Debug.Log("[XR Setup] Configurando OpenXR e Meta Quest para Android...");

            XRGeneralSettingsPerBuildTarget buildTargetSettings = null;
            EditorBuildSettings.TryGetConfigObject(k_SettingsKey, out buildTargetSettings);

            if (buildTargetSettings == null)
            {
                buildTargetSettings = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(buildTargetSettings, "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
                EditorBuildSettings.AddConfigObject(k_SettingsKey, buildTargetSettings, true);
            }

            BuildTargetGroup group = BuildTargetGroup.Android;
            XRGeneralSettings androidSettings = buildTargetSettings.SettingsForBuildTarget(group);
            if (androidSettings == null)
            {
                androidSettings = ScriptableObject.CreateInstance<XRGeneralSettings>();
                androidSettings.InitManagerOnStart = true;
                AssetDatabase.CreateAsset(androidSettings, "Assets/XR/XRGeneralSettings_Android.asset");
                buildTargetSettings.SetSettingsForBuildTarget(group, androidSettings);
            }
            androidSettings.InitManagerOnStart = true;

            XRManagerSettings manager = androidSettings.Manager;
            if (manager == null)
            {
                manager = ScriptableObject.CreateInstance<XRManagerSettings>();
                AssetDatabase.CreateAsset(manager, "Assets/XR/XRManagerSettings_Android.asset");
                androidSettings.Manager = manager;
            }
            manager.automaticLoading = true;
            manager.automaticRunning = true;

            // Atribui o OpenXRLoader ao Android
            XRPackageMetadataStore.AssignLoader(manager, typeof(UnityEngine.XR.OpenXR.OpenXRLoader).FullName, group);

            // Habilita as features do Meta Quest no OpenXR
            var featureSet = FeatureHelpers.GetFeatureWithIdForBuildTarget(group, "com.unity.openxr.feature.metaquest");
            if (featureSet != null)
            {
                featureSet.enabled = true;
            }

            var touchProfile = FeatureHelpers.GetFeatureWithIdForBuildTarget(group, "com.unity.openxr.feature.input.oculustouch");
            if (touchProfile != null)
            {
                touchProfile.enabled = true;
            }

            var touchPlusProfile = FeatureHelpers.GetFeatureWithIdForBuildTarget(group, "com.unity.openxr.feature.input.metaquestplus");
            if (touchPlusProfile != null)
            {
                touchPlusProfile.enabled = true;
            }

            EditorUtility.SetDirty(buildTargetSettings);
            EditorUtility.SetDirty(androidSettings);
            EditorUtility.SetDirty(manager);
            AssetDatabase.SaveAssets();

            Debug.Log("[XR Setup] SUCESSO! OpenXR e Meta Quest configurados para Android!");
        }
    }
}
