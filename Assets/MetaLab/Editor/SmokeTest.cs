using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using MetaLab;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Play-mode run without a headset (or on the Meta XR Simulator): switches every module on, exercises each option,
/// switches it off, and writes a report plus screenshots. -executeMethod SmokeTest.Run, no -quit.
/// </summary>
[InitializeOnLoad]
public static class SmokeTest
{
    private const string Flag = "MetaLab.SmokeTest";
    private static string Out => Environment.GetEnvironmentVariable("LAB_TEST_OUT") ?? "Logs/SmokeTest";

    static SmokeTest()
    {
        if (!SessionState.GetBool(Flag, false)) return;
        EditorApplication.update += Pump;
        EditorApplication.playModeStateChanged += state =>
        {
            if (state == PlayModeStateChange.EnteredPlayMode) new GameObject("SmokeRunner").AddComponent<SmokeRunner>().Folder = Out;
            if (state == PlayModeStateChange.EnteredEditMode) { SessionState.SetBool(Flag, false); EditorApplication.Exit(0); }
        };
    }

    /// <summary>Keeps play mode and the XR session advancing when the editor window is hidden or the PC is locked.</summary>
    private static void Pump()
    {
        if (!EditorApplication.isPlaying) return;
        if (EditorApplication.timeSinceStartup > _beat) { _beat = EditorApplication.timeSinceStartup + 1; Directory.CreateDirectory(Out); File.AppendAllText(Path.Combine(Out, "heartbeat.txt"), $"{EditorApplication.timeSinceStartup:0.0}s frame {Time.frameCount}\n"); }
        EditorApplication.QueuePlayerLoopUpdate();
        _view ??= Resources.FindObjectsOfTypeAll<EditorWindow>().FirstOrDefault(w => w.GetType().Name == "GameView");
        if (!_view) return;
        _view.Repaint();
        _repaint ??= typeof(EditorWindow).GetMethod("RepaintImmediately", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        _repaint?.Invoke(_view, null);
    }

    private static double _beat;
    private static EditorWindow _view;
    private static System.Reflection.MethodInfo _repaint;

    public static void Run()
    {
        SessionState.SetBool(Flag, true);
        EditorSceneManager.OpenScene(ProjectSetup.ScenePath);
        EditorApplication.isPlaying = true;
    }
}
