using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Meta.XR;
using Meta.XR.EnvironmentDepth;
using Meta.XR.MRUtilityKit;
using MetaLab;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;

/// <summary>
/// Reproducible project configuration: everything that would otherwise be clicked in the editor.
/// Menu: Meta Feature Lab. Command line: -executeMethod ProjectSetup.Configure / ProjectSetup.BuildApk
/// </summary>
public static class ProjectSetup
{
    private const string Root = "Assets/MetaLab";
    public const string ScenePath = Root + "/Main.unity";
    private const string HapticsFolder = Root + "/Haptics";
    private const string Core = "Packages/com.meta.xr.sdk.core";
    private const string Mruk = "Packages/com.meta.xr.mrutilitykit";

    private static readonly string[] AndroidFeatures =
    {
        "com.meta.openxr.feature.metaxr", "com.meta.openxr.feature.foveation", "com.meta.openxr.feature.spacewarp",
        "com.unity.openxr.feature.metaquest", "com.unity.openxr.feature.input.oculustouch", "com.unity.openxr.feature.input.metaquestpro",
        "com.unity.openxr.feature.input.metaquestplus",
        ExtendedRefreshRateFeature.FeatureId,
    };

    [MenuItem("Meta Feature Lab/1. Configure project")]
    public static void Configure()
    {
        Player();
        Pipeline();
        OpenXr(BuildTargetGroup.Android);
        OpenXr(BuildTargetGroup.Standalone);
        MetaConfig();
        CopyHaptics();
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        BuildScene();
        AssetDatabase.SaveAssets();
        Debug.Log("[Setup] Configure finished");
    }

    [MenuItem("Meta Feature Lab/2. Import TextMeshPro essentials")]
    public static void ImportTmp()
    {
        if (AssetDatabase.IsValidFolder("Assets/TextMesh Pro")) return;
        var package = Path.GetFullPath("Packages/com.unity.ugui/Package Resources/TMP Essential Resources.unitypackage");
        AssetDatabase.ImportPackage(package, false);
        Debug.Log("[Setup] TMP import requested: " + package);
    }

    private static void Player()
    {
        PlayerSettings.companyName = "MetaFeatureLab";
        PlayerSettings.productName = "Meta Feature Lab";
        PlayerSettings.bundleVersion = "1.0.1";
        PlayerSettings.Android.bundleVersionCode = 2;
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.metafeaturelab.app");
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
        PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.Android, ManagedStrippingLevel.Low);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel32;
        PlayerSettings.Android.targetSdkVersion = (AndroidSdkVersions)34;
        PlayerSettings.Android.forceInternetPermission = true;
        PlayerSettings.Android.optimizedFramePacing = false;
        PlayerSettings.Android.applicationEntry = AndroidApplicationEntry.Activity; // GameActivity causes ANRs on 6000.0.67f1.
        PlayerSettings.colorSpace = ColorSpace.Linear;
        PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { AssetDatabase.LoadAssetAtPath<Texture2D>(Root + "/Icon.png") }, IconKind.Any);
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });
        PlayerSettings.SetMobileMTRendering(NamedBuildTarget.Android, true);
        PlayerSettings.gpuSkinning = true;
        PlayerSettings.SplashScreen.show = false;
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
        PlayerSettings.runInBackground = true;
        PlayerSettings.muteOtherAudioSources = false;

        var settings = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]);
        settings.FindProperty("activeInputHandler").intValue = 1;
        settings.ApplyModifiedPropertiesWithoutUndo();

        AudioSettings.SetSpatializerPluginName("Meta XR Audio");
        var audio = AudioSettings.GetConfiguration();
        audio.sampleRate = 48000;
        audio.dspBufferSize = 512;
        AudioSettings.Reset(audio);
        var audioAsset = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/AudioManager.asset")[0]);
        audioAsset.FindProperty("m_SpatializerPlugin").stringValue = "Meta XR Audio";
        audioAsset.FindProperty("m_AmbisonicDecoderPlugin").stringValue = "Meta XR Audio";
        audioAsset.FindProperty("m_SampleRate").intValue = 48000;
        audioAsset.ApplyModifiedPropertiesWithoutUndo();
        EditorUserBuildSettings.androidBuildSubtarget = MobileTextureSubtarget.ASTC;
    }

    private static void Pipeline()
    {
        const string dataPath = Root + "/LabRenderer.asset", assetPath = Root + "/LabURP.asset";
        var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(dataPath);
        if (!data)
        {
            data = ScriptableObject.CreateInstance<UniversalRendererData>();
            data.postProcessData = null;
            data.intermediateTextureMode = IntermediateTextureMode.Auto;
            AssetDatabase.CreateAsset(data, dataPath);
            ResourceReloader.TryReloadAllNullIn(data, UniversalRenderPipelineAsset.packagePath);
        }
        data.postProcessData = null;
        EditorUtility.SetDirty(data);
        var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(assetPath);
        if (!urp)
        {
            urp = UniversalRenderPipelineAsset.Create(data);
            AssetDatabase.CreateAsset(urp, assetPath);
        }
        urp.msaaSampleCount = 4;
        urp.renderScale = 1;
        urp.supportsHDR = false;
        urp.supportsCameraDepthTexture = false;
        urp.supportsCameraOpaqueTexture = false;
        urp.shadowDistance = 0;
        urp.useSRPBatcher = true;
        EditorUtility.SetDirty(urp);
        GraphicsSettings.defaultRenderPipeline = urp;
        var graphics = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")[0]);
        graphics.FindProperty("m_InstancingStripping").intValue = 2; // Keep all.
        graphics.ApplyModifiedPropertiesWithoutUndo();
        for (var i = 0; i < QualitySettings.names.Length; i++)
        {
            QualitySettings.SetQualityLevel(i, false);
            QualitySettings.renderPipeline = urp;
            QualitySettings.vSyncCount = 0;
        }
    }

    private static void OpenXr(BuildTargetGroup group)
    {
        if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.settingsKey, out XRGeneralSettingsPerBuildTarget all) || !all)
        {
            Directory.CreateDirectory("Assets/XR");
            all = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
            AssetDatabase.CreateAsset(all, "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
            EditorBuildSettings.AddConfigObject(XRGeneralSettings.settingsKey, all, true);
        }
        if (!all.HasSettingsForBuildTarget(group)) all.CreateDefaultSettingsForBuildTarget(group);
        if (!all.HasManagerSettingsForBuildTarget(group)) all.CreateDefaultManagerSettingsForBuildTarget(group);
        var general = all.SettingsForBuildTarget(group);
        general.InitManagerOnStart = true;
        if (!general.Manager.activeLoaders.Any(l => l is OpenXRLoader))
            Debug.Log($"[Setup] OpenXR loader for {group}: {XRPackageMetadataStore.AssignLoader(general.Manager, typeof(OpenXRLoader).FullName, group)}");
        EditorUtility.SetDirty(general);
        EditorUtility.SetDirty(general.Manager);

        FeatureHelpers.RefreshFeatures(group);
        var settings = OpenXRSettings.GetSettingsForBuildTargetGroup(group);
        settings.renderMode = OpenXRSettings.RenderMode.SinglePassInstanced;
        settings.depthSubmissionMode = group == BuildTargetGroup.Android ? OpenXRSettings.DepthSubmissionMode.Depth16Bit : OpenXRSettings.DepthSubmissionMode.None;
        foreach (var feature in settings.GetFeatures<OpenXRFeature>())
        {
            var id = FeatureId(feature);
            var type = feature.GetType().Name;
            var wanted = AndroidFeatures.Contains(id) || type is "ARSessionFeature" or "AROcclusionFeature" or "OculusTouchControllerProfile" or "OculusTouchControllerProximityProfile"
                or "MetaQuestTouchProControllerProfile" or "MetaQuestTouchPlusControllerProfile";
            // The detached Touch Plus profile suggests thumbrest/force, which that controller lacks, so OpenXR rejects the whole profile.
            // OVRInput registers its own detached bindings, so none of the detached profiles are needed.
            if (type.StartsWith("Detached")) wanted = false;
            // With foveation on, Subsampled Layout shows enlarged, misplaced tiles in the right eye (Quest 3, Horizon OS v210).
            if (type == "MetaXRSubsampledLayout") wanted = false;
            // Hidden feature of Unity's Meta OpenXR package. When it is off, the build leaves out libUnityARFoundationMeta.so and
            // the app crashes at startup on the headset.
            if (type == "OpenXRLifeCycleFeature") wanted = true;
            if (group == BuildTargetGroup.Standalone && type == "MetaXRSpaceWarp") wanted = false;
            feature.enabled = wanted;
            EditorUtility.SetDirty(feature);
            if (wanted) Debug.Log($"[Setup] {group} feature on: {type} ({id})");
        }
        EditorUtility.SetDirty(settings);
    }

    private static string FeatureId(OpenXRFeature f)
    {
        var p = new SerializedObject(f).FindProperty("featureIdInternal");
        return p != null ? p.stringValue : "";
    }

    private static void MetaConfig()
    {
        var c = OVRProjectConfig.CachedProjectConfig;
        c.targetDeviceTypes = new List<OVRProjectConfig.DeviceType> { OVRProjectConfig.DeviceType.Quest3, OVRProjectConfig.DeviceType.Quest3S, OVRProjectConfig.DeviceType.QuestPro };
        c.handTrackingSupport = OVRProjectConfig.HandTrackingSupport.ControllersAndHands;
        c.handTrackingFrequency = OVRProjectConfig.HandTrackingFrequency.LOW; // Fast Motion Mode is requested at runtime.
        c.anchorSupport = OVRProjectConfig.AnchorSupport.Enabled;
        c.sharedAnchorSupport = OVRProjectConfig.FeatureSupport.Supported;
        c.renderModelSupport = OVRProjectConfig.RenderModelSupport.Enabled;
        c.bodyTrackingSupport = OVRProjectConfig.FeatureSupport.Supported;
        c.faceTrackingSupport = OVRProjectConfig.FeatureSupport.Supported;
        c.eyeTrackingSupport = OVRProjectConfig.FeatureSupport.None;
        c.colocationSessionSupport = OVRProjectConfig.FeatureSupport.Supported;
        c.sceneSupport = OVRProjectConfig.FeatureSupport.Required;
        c.boundaryVisibilitySupport = OVRProjectConfig.FeatureSupport.Supported;
        c.insightPassthroughSupport = OVRProjectConfig.FeatureSupport.Supported;
        c.isPassthroughCameraAccessEnabled = true;
        c.requiresSystemKeyboard = true;
        c.metaXrFeaturePromptDeclined = true; // Features are chosen explicitly in OpenXr().
        c.useOpenXRPromptDeclined = true;
        c.experimentalFeaturesEnabled = true; // Stationary tracking origin and other preview features.
        c.systemLoadingScreenBackground = OVRProjectConfig.SystemLoadingScreenBackground.ContextualPassthrough;
        OVRProjectConfig.CommitProjectConfig(c);

        var r = OVRRuntimeSettings.GetRuntimeSettings();
        r.HandSkeletonVersion = OVRHandSkeletonVersion.OpenXR;
        r.colorSpace = OVRManager.ColorSpace.P3;
        r.RequestsAudioFaceTracking = true;
        r.RequestsVisualFaceTracking = false;
        r.EnableFaceTrackingVisemesOutput = true;
        r.BodyTrackingFidelity = OVRPlugin.BodyTrackingFidelity2.High;
        r.BodyTrackingJointSet = OVRPlugin.BodyJointSet.FullBody;
        OVRRuntimeSettings.CommitRuntimeSettings(r);
    }

    private static void CopyHaptics()
    {
        if (AssetDatabase.IsValidFolder(HapticsFolder)) return;
        var source = Path.GetFullPath("Packages/com.meta.xr.sdk.haptics/Samples~/HapticPacks/Haptics");
        Directory.CreateDirectory(HapticsFolder);
        // One or two clips per pack keeps the list browsable.
        foreach (var dir in Directory.GetDirectories(source).OrderBy(d => d))
        foreach (var file in Directory.GetFiles(dir, "*.haptic").OrderBy(f => f).Take(2))
            File.Copy(file, Path.Combine(HapticsFolder, Path.GetFileName(file)), true);
        AssetDatabase.Refresh();
    }

    private static T Load<T>(string path) where T : UnityEngine.Object
    {
        var asset = AssetDatabase.LoadAssetAtPath<T>(path);
        if (!asset) throw new BuildFailedException("Missing asset: " + path);
        return asset;
    }

    private static GameObject Spawn(string path, Transform parent = null)
    {
        var go = (GameObject)PrefabUtility.InstantiatePrefab(Load<GameObject>(path));
        go.transform.SetParent(parent, false);
        return go;
    }

    private static void SetEnum(Component c, string field, int value)
    {
        var so = new SerializedObject(c);
        var p = so.FindProperty(field) ?? throw new BuildFailedException($"{c.GetType().Name}.{field} not found");
        p.intValue = value;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    public static void BuildScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = Color.gray;
        RenderSettings.skybox = null;

        var light = new GameObject("Light").AddComponent<Light>();
        light.type = LightType.Directional;
        light.transform.rotation = Quaternion.Euler(50, -30, 0);

        var rigObject = Spawn(Core + "/Prefabs/OVRCameraRig.prefab");
        var rig = rigObject.GetComponent<OVRCameraRig>();
        rig.EnsureGameObjectIntegrity();
        var manager = rigObject.GetComponent<OVRManager>();
        manager.trackingOriginType = OVRManager.TrackingOrigin.FloorLevel;
        manager.isInsightPassthroughEnabled = true;
        manager.launchSimultaneousHandsControllersOnStartup = false;
        manager.SimultaneousHandsAndControllersEnabled = false;
        manager.controllerDrivenHandPosesType = OVRManager.ControllerDrivenHandPosesType.None;
        manager.colorGamut = OVRManager.ColorSpace.P3;
        manager.quest3MaxDynamicResolutionScale = 1.3f;

        var camera = rig.centerEyeAnchor.GetComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.clear;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 100;
        var extra = camera.GetUniversalAdditionalCameraData();
        extra.renderPostProcessing = false;
        extra.renderShadows = false;

        var passthrough = new GameObject("Passthrough").AddComponent<OVRPassthroughLayer>();
        SetPassthroughUnderlay(passthrough);

        var hands = new OVRHand[2];
        var models = new List<GameObject>();
        for (var i = 0; i < 2; i++)
        {
            var right = i == 1;
            var hand = Spawn(Core + "/Prefabs/OVRHandPrefab.prefab", right ? rig.rightHandAnchor : rig.leftHandAnchor);
            hand.name = right ? "RightHand" : "LeftHand";
            hands[i] = hand.GetComponent<OVRHand>();
            SetEnum(hands[i], "HandType", i);
            var skeleton = hand.GetComponent<OVRSkeleton>();
            SetEnum(skeleton, "_skeletonType", (int)(right ? OVRSkeleton.SkeletonType.XRHandRight : OVRSkeleton.SkeletonType.XRHandLeft));
            SetEnum(hand.GetComponent<OVRMesh>(), "_meshType", (int)(right ? OVRSkeleton.SkeletonType.XRHandRight : OVRSkeleton.SkeletonType.XRHandLeft));
            hands[i].m_showState = OVRInput.InputDeviceShowState.ControllerNotInHand;
            var handMaterial = new Material(Shader.Find("Universal Render Pipeline/Simple Lit")) { color = new Color(0.45f, 0.58f, 0.85f) };
            handMaterial.SetColor("_BaseColor", new Color(0.45f, 0.58f, 0.85f));
            var materialPath = $"{Root}/Hand{i}.mat";
            AssetDatabase.DeleteAsset(materialPath);
            AssetDatabase.CreateAsset(handMaterial, materialPath);
            hand.GetComponent<SkinnedMeshRenderer>().sharedMaterials = new[] { handMaterial };

            foreach (var detached in new[] { false, true })
            {
                var parent = detached ? (right ? rig.rightControllerAnchor : rig.leftControllerAnchor) : (right ? rig.rightHandAnchor : rig.leftHandAnchor);
                var model = Spawn(Core + "/Prefabs/OVRControllerPrefab.prefab", parent);
                model.name = (right ? "Right" : "Left") + (detached ? "ControllerDetached" : "Controller");
                var helper = model.GetComponent<OVRControllerHelper>();
                helper.m_controller = right ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch;
                helper.m_showState = detached ? OVRInput.InputDeviceShowState.ControllerNotInHand : OVRInput.InputDeviceShowState.ControllerInHandOrNoHand;
                helper.showWhenHandsArePoweredByNaturalControllerPoses = true;
                models.Add(model);
            }
        }

        var environment = new GameObject("Environment");
        environment.SetActive(true);
        var depth = Child<EnvironmentDepthManager>(environment, "Depth");
        SetEnum(depth, "_occlusionShadersMode", (int)OcclusionShadersMode.None);
        var raycaster = Child<EnvironmentRaycastManager>(environment, "Raycast");
        var cameraLeft = Child<PassthroughCameraAccess>(environment, "CameraLeft");
        cameraLeft.CameraPosition = PassthroughCameraAccess.CameraPositionType.Left;
        var cameraRight = Child<PassthroughCameraAccess>(environment, "CameraRight");
        cameraRight.CameraPosition = PassthroughCameraAccess.CameraPositionType.Right;

        var mruk = Spawn(Mruk + "/Core/Tools/MRUK.prefab").GetComponent<MRUK>();
        mruk.SceneSettings.LoadSceneOnStartup = false;
        mruk.SceneSettings.DataSource = MRUK.SceneDataSource.Device;
        mruk.EnableWorldLock = true;

        var lab = new GameObject("Lab").AddComponent<Lab>();
        lab.rig = rig;
        lab.manager = manager;
        lab.passthrough = passthrough;
        lab.leftHand = hands[0];
        lab.rightHand = hands[1];
        lab.controllerModels = models.ToArray();
        lab.depth = depth;
        lab.raycaster = raycaster;
        lab.cameraLeft = cameraLeft;
        lab.cameraRight = cameraRight;
        lab.mruk = mruk;
        lab.sampleRooms = new[] { "MeshLivingRoom1", "MeshBedroom1", "MeshOffice1" }.Select(r => Load<TextAsset>($"{Mruk}/Core/Rooms/Json/{r}.json")).ToArray();
        lab.shaders = AssetDatabase.FindAssets("t:Shader", new[] { Root + "/Shaders" }).Select(g => AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(g))).Append(Shader.Find("Universal Render Pipeline/Unlit")).ToArray();
        lab.keepMaterials = new[] { KeepInstanced("MetaLab/Surface") };
        lab.hapticClips = AssetDatabase.FindAssets("", new[] { HapticsFolder }).Select(g => AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(AssetDatabase.GUIDToAssetPath(g))).Where(o => o is Oculus.Haptics.HapticClip).ToArray();
        var guardian = AssetDatabase.LoadAssetAtPath<Material>(Root + "/Guardian.mat");
        if (!guardian)
        {
            AssetDatabase.CopyAsset(Mruk + "/Core/Materials/FakeGuardian.mat", Root + "/Guardian.mat");
            guardian = AssetDatabase.LoadAssetAtPath<Material>(Root + "/Guardian.mat");
        }
        lab.guardianMaterial = guardian;
        lab.spaceMapPrefab = Load<GameObject>(Mruk + "/Core/Tools/SpaceMapGPU.prefab");
        lab.runtimeControllerPrefab = Load<GameObject>(Core + "/Prefabs/OVRRuntimeControllerPrefab.prefab");
        BuildInteraction(lab, rigObject.transform);
        Debug.Log($"[Setup] shaders {lab.shaders.Length}, haptic clips {lab.hapticClips.Length}, rooms {lab.sampleRooms.Length}");

        EditorSceneManager.SaveScene(scene, ScenePath);
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
    }

    /// <summary>Gfx creates its materials at runtime, so without an asset using instancing Unity would strip those variants.</summary>
    private static Material KeepInstanced(string shader)
    {
        var path = $"{Root}/KeepInstancing.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (!m) { m = new Material(Shader.Find(shader)); AssetDatabase.CreateAsset(m, path); }
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    private static Material InteractionMaterial(string name, Color color)
    {
        var path = $"{Root}/{name}.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m) return m;
        m = new Material(Shader.Find("Universal Render Pipeline/Simple Lit"));
        m.SetColor("_BaseColor", color);
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    /// <summary>Does what the Interaction SDK's editor auto-wiring does, then turns off locomotion: it would push you through your real room.</summary>
    private static void WireInteraction(GameObject root, OVRCameraRig rig)
    {
        foreach (var c in root.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (!c) continue;
            var so = new SerializedObject(c);
            void Set(string field, UnityEngine.Object value)
            {
                var p = so.FindProperty(field);
                if (p != null && p.propertyType == SerializedPropertyType.ObjectReference && !p.objectReferenceValue) p.objectReferenceValue = value;
            }
            Set("_ovrCameraRig", rig);
            Set("_centerEyeCamera", rig.centerEyeAnchor.GetComponent<Camera>());
            Set("_playerOrigin", rig.transform);
            Set("_playerEyes", rig.centerEyeAnchor);
            so.ApplyModifiedPropertiesWithoutUndo();
            if (c.GetType().Name is "FirstPersonLocomotor" or "TunnelingEffect" or "LocomotionTunneling" or "WallPenetrationTunneling") c.gameObject.SetActive(false);
        }
    }

    /// <summary>Interaction SDK rig plus a few grabbable cubes and one poke button. Both roots start inactive.</summary>
    private static void BuildInteraction(Lab lab, Transform rig)
    {
        var interactors = Spawn("Packages/com.meta.xr.sdk.interaction.ovr/Runtime/Prefabs/OVRComprehensiveInteractionRig.prefab", rig);
        interactors.name = "InteractionRig";
        WireInteraction(interactors, rig.GetComponent<OVRCameraRig>());
        interactors.SetActive(false);
        lab.interactionRig = interactors;

        var root = new GameObject("InteractionPlayground");
        root.SetActive(false);
        lab.interactionPlayground = root;
        var spots = new[] { new Vector3(-0.2f, 0, 0), new Vector3(0, 0, 0), new Vector3(0.2f, 0, 0), new Vector3(-0.45f, 0.35f, 1.1f), new Vector3(0.45f, 0.35f, 1.1f) };
        for (var i = 0; i < spots.Length; i++)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = i < 3 ? $"Cube {i + 1}" : $"Far cube {i - 2}";
            cube.transform.SetParent(root.transform, false);
            cube.transform.localPosition = spots[i];
            cube.transform.localScale = Vector3.one * 0.09f;
            cube.GetComponent<Renderer>().sharedMaterial = InteractionMaterial("Cube" + i, Palette.Cycle[i]);
            var body = cube.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            var grabbable = cube.AddComponent<Oculus.Interaction.Grabbable>();
            grabbable.InjectOptionalRigidbody(body);
            grabbable.InjectOptionalThrowWhenUnselected(false);
            var hand = cube.AddComponent<Oculus.Interaction.HandGrab.HandGrabInteractable>();
            hand.InjectRigidbody(body);
            hand.InjectOptionalPointableElement(grabbable);
            var grab = cube.AddComponent<Oculus.Interaction.GrabInteractable>();
            grab.InjectRigidbody(body);
            grab.InjectOptionalPointableElement(grabbable);
            var farHand = cube.AddComponent<Oculus.Interaction.HandGrab.DistanceHandGrabInteractable>();
            farHand.InjectRigidbody(body);
            farHand.InjectOptionalPointableElement(grabbable);
            var far = cube.AddComponent<Oculus.Interaction.DistanceGrabInteractable>();
            far.InjectRigidbody(body);
            far.InjectOptionalPointableElement(grabbable);
        }

        var button = new GameObject("PokeButton");
        button.transform.SetParent(root.transform, false);
        button.transform.localPosition = new Vector3(0, 0.2f, 0.05f);
        var face = GameObject.CreatePrimitive(PrimitiveType.Cube);
        UnityEngine.Object.DestroyImmediate(face.GetComponent<Collider>());
        face.transform.SetParent(button.transform, false);
        face.transform.localPosition = new Vector3(0, 0, 0.006f);
        face.transform.localScale = new Vector3(0.12f, 0.12f, 0.01f);
        face.GetComponent<Renderer>().sharedMaterial = InteractionMaterial("PokeFace", Palette.Blue);
        var plane = button.AddComponent<Oculus.Interaction.Surfaces.PlaneSurface>();
        plane.InjectAllPlaneSurface(Oculus.Interaction.Surfaces.PlaneSurface.NormalFacing.Backward, false);
        var clipper = button.AddComponent<Oculus.Interaction.Surfaces.BoundsClipper>();
        clipper.Size = new Vector3(0.12f, 0.12f, 0.1f);
        var clipped = button.AddComponent<Oculus.Interaction.Surfaces.ClippedPlaneSurface>();
        clipped.InjectAllClippedPlaneSurface(plane, new Oculus.Interaction.Surfaces.IBoundsClipper[] { clipper });
        var poke = button.AddComponent<Oculus.Interaction.PokeInteractable>();
        poke.InjectAllPokeInteractable(clipped);
        var counter = button.AddComponent<PokeCounter>();
        counter.Poke = poke;
        counter.Face = face.GetComponent<Renderer>();
    }

    private static void SetPassthroughUnderlay(OVRPassthroughLayer layer)
    {
        layer.textureOpacity = 1;
        layer.hidden = false;
    }

    private static T Child<T>(GameObject parent, string name) where T : MonoBehaviour
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent.transform, false);
        var c = go.AddComponent<T>();
        c.enabled = false;
        return c;
    }

    [MenuItem("Meta Feature Lab/3. Build APK")]
    public static void BuildApk()
    {
        Directory.CreateDirectory("Build");
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { ScenePath },
            locationPathName = "Build/MetaFeatureLab.apk",
            target = BuildTarget.Android,
            targetGroup = BuildTargetGroup.Android,
            options = BuildOptions.None,
        });
        var s = report.summary;
        var missing = s.result == BuildResult.Succeeded ? MissingLibraries("Build/MetaFeatureLab.apk") : "";
        if (missing != "") Debug.LogError($"[Setup] Native libraries missing from the APK: {missing}");
        Debug.Log($"[Setup] Build {s.result}: {s.totalErrors} errors, {s.totalSize / 1048576} MB, {s.totalTime}");
        if (Application.isBatchMode) EditorApplication.Exit(s.result == BuildResult.Succeeded && s.totalErrors == 0 && missing == "" ? 0 : 1);
    }

    /// <summary>Packages can drop native libraries from a build without an error, which only shows as a crash on the headset.</summary>
    private static string MissingLibraries(string apk)
    {
        var needed = new[] { "libOVRPlugin", "libUnityOpenXR", "libUnityARFoundationMeta", "libopenxr_loader", "libmrutilitykitshared", "libhaptics_sdk", "libMetaXRAudioUnity", "libInteractionSdk" };
        using var zip = System.IO.Compression.ZipFile.OpenRead(apk);
        var present = zip.Entries.Select(e => e.FullName).ToHashSet();
        return string.Join(", ", needed.Where(n => !present.Contains($"lib/arm64-v8a/{n}.so")));
    }
}
