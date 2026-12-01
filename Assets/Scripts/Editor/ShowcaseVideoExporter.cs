#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Herramienta de exportación: trabaja con instancias temporales y no guarda escenas del juego.
public static partial class ShowcaseVideoExporter
{
    private static readonly string[] ModelPaths = {
        "Assets/Resources/Characters/DonaRosa.fbx", "Assets/Resources/Characters/CholitaPacena.fbx",
        "Assets/Resources/OficialCapibaraLocal.prefab", "Assets/Resources/Characters/CapibaraCasero.fbx",
        "Assets/Resources/Characters/PerritoCasero.fbx", "Assets/Prefabs/Plato_Paceno.fbx",
        "Assets/Prefabs/plato_pacenio.fbx", "Assets/Prefabs/ApiConPastel.fbx",
        "Assets/Prefabs/SandwichDeChola.fbx", "Assets/Prefabs/EnsaladaDeFrutas.fbx" };

    public static void Inspect()
    {
        Directory.CreateDirectory("Logs/Showcase");
        var lines = new List<string>();
        foreach (string path in ModelPaths)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path); if (asset == null) continue;
            var instance = UnityEngine.Object.Instantiate(asset);
            lines.Add("ASSET: " + path);
            foreach (var t in instance.GetComponentsInChildren<Transform>(true))
                lines.Add(t.name + " | " + t.localPosition.ToString("F3") + " | " + (t.GetComponent<Renderer>() != null ? "renderer" : ""));
            foreach (var rig in instance.GetComponentsInChildren<CharacterVisualRig>(true))
                lines.Add("RIG: " + rig.designId + " HEAD=" + (rig.head != null ? rig.head.name : "-") + " ARM=" + (rig.leftArm != null ? rig.leftArm.name : "-"));
            UnityEngine.Object.DestroyImmediate(instance);
        }
        EditorSceneManager.OpenScene("Assets/Scenes/KitchenScene.unity");
        var player = UnityEngine.Object.FindAnyObjectByType<PlayerController>();
        if (player != null)
        {
            lines.Add("PLAYER HIERARCHY:");
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) lines.Add(t.name);
        }
        File.WriteAllLines("Logs/Showcase/model-inspection.txt", lines);
        Debug.Log("Inspección de modelos completada.");
    }
}
#endif
