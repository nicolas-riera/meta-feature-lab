using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MetaLab;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.XR.OpenXR.Features;

/// <summary>Prints what Meta's Project Setup Tool and Unity's OpenXR validation still complain about, plus materials URP can't draw.</summary>
public static class Checks
{
    private const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    [MenuItem("Meta Feature Lab/4. Run project checks")]
    public static void Run()
    {
        EditorSceneManager.OpenScene(ProjectSetup.ScenePath);
        const BuildTargetGroup group = BuildTargetGroup.Android;

        var tasks = (IEnumerable)typeof(OVRProjectSetup).GetMethod("GetTasks", All, null, new[] { typeof(BuildTargetGroup) }, null).Invoke(null, new object[] { group });
        foreach (var task in tasks)
        {
            object Call(string name)
            {
                var t = task.GetType();
                var method = t.GetMethod(name, All, null, new[] { typeof(BuildTargetGroup) }, null);
                if (method != null) return method.Invoke(task, new object[] { group });
                var value = t.GetProperty(name, All)?.GetValue(task);
                if (value is Func<BuildTargetGroup, bool> f) return f(group);
                return value?.GetType().GetMethod("GetValue", new[] { typeof(BuildTargetGroup) })?.Invoke(value, new object[] { group }) ?? value;
            }
            try
            {
                if (Call("Valid") is false || Call("IsDone") is true) continue;
                if (Call("Level")?.ToString() == "Hidden") continue;
                Debug.Log($"[Check] Meta {Call("Level")}: {Call("Message")}");
            }
            catch (Exception e) { Debug.Log($"[Check] Meta rule unreadable: {e.InnerException?.Message ?? e.Message}"); }
        }

        var issues = new List<OpenXRFeature.ValidationRule>();
        UnityEditor.XR.OpenXR.OpenXRProjectValidation.GetCurrentValidationIssues(issues, group);
        foreach (var i in issues) Debug.Log($"[Check] OpenXR {(i.error ? "ERROR" : "warning")}: {i.message}");

        foreach (var f in UnityEngine.XR.OpenXR.OpenXRSettings.GetSettingsForBuildTargetGroup(group).GetFeatures<OpenXRFeature>().Where(f => f.enabled))
        {
            var api = new SerializedObject(f).FindProperty("targetOpenXRApiVersion")?.stringValue;
            if (!string.IsNullOrEmpty(api)) Debug.Log($"[Check] OpenXR api {api} requested by {f.GetType().Name}");
        }

        foreach (var path in AssetDatabase.GetDependencies(ProjectSetup.ScenePath, true).Where(p => p.EndsWith(".mat")))
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m || !m.shader) { Debug.Log($"[Check] material without shader: {path}"); continue; }
            var pipeline = m.shader.FindSubshaderTagValue(0, new UnityEngine.Rendering.ShaderTagId("RenderPipeline")).name;
            var light = Enumerable.Range(0, m.shader.passCount).Select(p => m.shader.FindPassTagValue(p, new UnityEngine.Rendering.ShaderTagId("LightMode")).name).Distinct();
            Debug.Log($"[Check] material {path.Split('/').Last()}: {m.shader.name} | pipeline '{pipeline}' | {string.Join(",", light)}");
        }
        Debug.Log("[Check] finished");
    }
}
