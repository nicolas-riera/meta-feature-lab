using System;
using System.Collections.Generic;
using System.Linq;
using Meta.XR;
using Meta.XR.EnvironmentDepth;
using Meta.XR.MRUtilityKit;
using TMPro;
using UnityEngine;

namespace MetaLab
{
    /// <summary>Application root: holds scene references, owns modules, input, UI and the per-frame draw flush.</summary>
    [DefaultExecutionOrder(500)]
    public class Lab : MonoBehaviour
    {
        [Header("Rig")]
        public OVRCameraRig rig;
        public OVRManager manager;
        public OVRPassthroughLayer passthrough;
        public OVRHand leftHand, rightHand;
        public GameObject[] controllerModels;

        [Header("Environment")]
        public EnvironmentDepthManager depth;
        public EnvironmentRaycastManager raycaster;
        public PassthroughCameraAccess cameraLeft, cameraRight;
        public MRUK mruk;
        public TextAsset[] sampleRooms;

        [Header("Assets")]
        public Shader[] shaders;
        [Tooltip("Referenced so the build keeps the instancing shader variants Gfx needs.")] public Material[] keepMaterials;
        public UnityEngine.Object[] hapticClips;
        public Material guardianMaterial;
        public GameObject spaceMapPrefab, runtimeControllerPrefab, interactionRig, interactionPlayground;

        public static Lab I { get; private set; }
        public static Vector3 HeadPosition => I && I.rig && I.rig.centerEyeAnchor ? I.rig.centerEyeAnchor.position : Vector3.up * 1.6f;
        public static Transform Head => I.rig.centerEyeAnchor;
        public static Transform Tracking => I.rig.trackingSpace;

        public readonly List<LabModule> Modules = new();
        public Pointer[] Pointers { get; private set; }
        public LabPanel Panel { get; private set; }
        public Camera Cam { get; private set; }
        private readonly List<Pointer> _pointerBuffer = new();
        private float _summonTimer = 0.7f;
        private bool _summoned;
        private float _waited;

        /// <summary>True in the editor test-run, where no Android permission dialog exists.</summary>
        public static bool IsDevice => Application.platform == RuntimePlatform.Android;

        public static Shader FindShader(string shaderName)
        {
            if (I && I.shaders != null)
                foreach (var s in I.shaders)
                    if (s && s.name == shaderName) return s;
            return Shader.Find(shaderName);
        }

        public static Material Unlit(Color color, Texture tex = null)
        {
            var m = new Material(FindShader("MetaLab/Unlit"));
            m.SetColor("_BaseColor", color);
            if (tex) m.SetTexture("_BaseMap", tex);
            return m;
        }

        public T Get<T>() where T : LabModule => Modules.OfType<T>().FirstOrDefault();
        public LabModule Get(string id) => Modules.FirstOrDefault(m => m.Id == id);
        public bool IsOn(string id) { var m = Get(id); return m && m.On; }

        private void Awake()
        {
            I = this;
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
            Gfx.Init();
            Cam = rig.GetComponentsInChildren<Camera>(true).First(c => c.name == "CenterEyeAnchor");
            Pointers = new[] { new Pointer(false), new Pointer(true) };
            SeparateHandsAndControllers();
        }

        private void Start()
        {
            foreach (var type in ModuleCatalog.Types)
            {
                var go = new GameObject(type.Name);
                go.transform.SetParent(transform, false);
                var module = (LabModule)go.AddComponent(type);
                try { module.Setup(); }
                catch (Exception e) { module.Fail(e); }
                Modules.Add(module);
            }
            Panel = new GameObject("LabPanel").AddComponent<LabPanel>();
            Panel.Build(this);
            foreach (var m in Modules.Where(m => m.OnByDefault)) SetOn(m, true);
            RefreshCamera();
            if (OVRManager.display != null) OVRManager.display.RecenteredPose += Panel.Summon;
        }

        /// <summary>Turns a module on or off, resolving permissions, prerequisites and conflicts.</summary>
        public void SetOn(LabModule module, bool on)
        {
            if (module.On == on || module.Kind == ModuleKind.Settings) return;
            if (!on)
            {
                foreach (var dependant in Modules.Where(m => m.On && m.Requires.Contains(module.Id)).ToList()) SetOn(dependant, false);
                module.Switch(false);
                RefreshCamera();
                return;
            }

            var reason = module.Unsupported();
            if (reason != null) { Toast($"{module.Title}: {reason}"); return; }

            var missing = module.Permissions.Where(p => !Permissions.Has(p)).ToArray();
            if (missing.Length > 0)
            {
                Toast($"{module.Title}: waiting for permission");
                Permissions.Request(missing, granted =>
                {
                    if (granted) SetOn(module, true);
                    else Toast($"{module.Title}: permission denied. Allow it in Settings > Privacy > App permissions.");
                });
                return;
            }

            foreach (var id in module.Requires)
            {
                var needed = Get(id);
                if (needed && !needed.On) SetOn(needed, true);
                if (needed && !needed.On) { Toast($"{module.Title} needs {needed.Title}"); return; }
            }

            var stopped = new List<string>();
            foreach (var other in Modules.Where(m => m != module && m.On && Conflict(module, m)).ToList())
            {
                SetOn(other, false);
                stopped.Add(other.Title);
            }
            module.Switch(true);
            if (stopped.Count > 0) Toast($"{module.Title} on. Turned off (incompatible): {string.Join(", ", stopped)}");
            RefreshCamera();
        }

        public static bool Conflict(LabModule a, LabModule b) => a.Conflicts.Contains(b.Id) || b.Conflicts.Contains(a.Id);

        public static void Toast(string message)
        {
            Debug.Log("[Lab] " + message);
            if (I && I.Panel) I.Panel.Toast(message);
        }

        /// <summary>Passthrough is an underlay, so the camera must clear to transparent for it to show.</summary>
        public void RefreshCamera()
        {
            var world = IsOn("vrworld");
            var see = IsOn("passthrough") && !world;
            Cam.clearFlags = CameraClearFlags.SolidColor;
            Cam.backgroundColor = see ? Color.clear : new Color(0.025f, 0.035f, 0.07f, 1);
        }

        private void Update()
        {
            // Place the panel once the headset is worn and tracked, with a timeout so it always appears.
            _waited += Time.unscaledDeltaTime;
            if (!_summoned)
            {
                if (OVRManager.hasVrFocus && Head.localPosition.sqrMagnitude > 1e-4f) _summonTimer -= Time.unscaledDeltaTime;
                if (_summonTimer <= 0 || _waited > 8) { _summoned = true; Panel.Summon(); }
            }
            if (OVRInput.GetDown(OVRInput.Button.Start) || (OVRInput.GetDown(OVRInput.Button.Start, OVRInput.Controller.Hands))) Panel.Summon();

            RefreshControllerModels();
            PlaceHandsAndControllers();
            foreach (var p in Pointers) p.Refresh();
            Grabbable.Tick(Pointers);
            Panel.Tick(Pointers);

            foreach (var m in Modules)
            {
                if (!m.On && m.Kind != ModuleKind.Settings) continue;
                try { m.Tick(); }
                catch (Exception e) { m.Fail(e); if (m.On) m.Switch(false); }
            }
            AvatarView.Tick(this);
            foreach (var p in Pointers) p.DrawRay();
        }

        private void LateUpdate() => Gfx.Flush();

        private readonly Transform[] _controllerAnchors = new Transform[2];
        /// <summary>Follows the controller itself, held or not.</summary>
        public Transform ControllerAnchor(bool right) => _controllerAnchors[right ? 1 : 0];

        /// <summary>
        /// The rig has one anchor per side, for the hand or the controller. That is not enough when both are tracked (hands +
        /// controllers, capsense), so each one gets its own place here.
        /// </summary>
        private void SeparateHandsAndControllers()
        {
            for (var i = 0; i < 2; i++)
            {
                _controllerAnchors[i] = new GameObject(i == 1 ? "RightController" : "LeftController").transform;
                _controllerAnchors[i].SetParent(Tracking, false);
            }
            foreach (var model in controllerModels)
                if (model && model.TryGetComponent<OVRControllerHelper>(out var helper))
                    model.transform.SetParent(ControllerAnchor(helper.m_controller == OVRInput.Controller.RTouch), false);
            foreach (var hand in new[] { leftHand, rightHand }) if (hand) hand.transform.SetParent(Tracking, false);
        }

        private void PlaceHandsAndControllers()
        {
            foreach (var p in Pointers)
            {
                if (OVRInput.IsControllerConnected(p.Controller))
                    ControllerAnchor(p.Right).SetLocalPositionAndRotation(OVRInput.GetLocalControllerPosition(p.Controller), OVRInput.GetLocalControllerRotation(p.Controller));
                if (!p.Hand || !p.Hand.IsDataValid) continue;
                var wrist = ((OVRSkeleton.IOVRSkeletonDataProvider)p.Hand).GetSkeletonPoseData().RootPose;
                p.Hand.transform.SetLocalPositionAndRotation(wrist.Position.FromFlippedZVector3f(), wrist.Orientation.FromFlippedZQuatf());
            }
        }

        /// <summary>
        /// OVRControllerHelper picks its model once at startup. If the controllers are not awake yet it settles on Touch Plus,
        /// even for Touch Pro, so the model is corrected here as soon as the headset reports a type. A controller lying on the
        /// table can be reported as Touch Plus by mistake, so Touch Pro on either side wins.
        /// </summary>
        private void RefreshControllerModels()
        {
            var plus = false;
            var pro = false;
            foreach (var hand in new[] { OVRPlugin.Hand.HandLeft, OVRPlugin.Hand.HandRight })
            {
                var held = OVRPlugin.GetCurrentInteractionProfile(hand);
                pro |= held == OVRPlugin.InteractionProfile.TouchPro || OVRPlugin.GetCurrentDetachedInteractionProfile(hand) == OVRPlugin.InteractionProfile.TouchPro;
                plus |= held == OVRPlugin.InteractionProfile.TouchPlus;
            }
            if (pro) ProControllers = true;
            else if (plus) ProControllers = false;
            else return;
            var type = System.Enum.ToObject(HelperType.FieldType, ProControllers ? 4 : 5); // ControllerType.TouchPro : TouchPlus
            foreach (var model in controllerModels)
            {
                var helper = model ? model.GetComponent<OVRControllerHelper>() : null;
                if (!helper || !(bool)HelperReady.GetValue(helper) || HelperType.GetValue(helper).Equals(type)) continue;
                HelperType.SetValue(helper, type);
                HelperCached.SetValue(helper, false); // Makes the helper swap its model on its next update.
                Debug.Log($"[Lab] {helper.name}: {type}");
            }
        }

        /// <summary>True once Touch Pro controllers were seen.</summary>
        public bool ProControllers { get; private set; }
        private static readonly System.Reflection.FieldInfo HelperReady = HelperField("m_controllerModelsInitialized"), HelperCached = HelperField("m_prevControllerConnectedCached"), HelperType = HelperField("activeControllerType");
        private static System.Reflection.FieldInfo HelperField(string field) =>
            typeof(OVRControllerHelper).GetField(field, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        public static TextMeshPro Label(string text, Vector3 position, float size, Transform parent = null)
        {
            var go = new GameObject("Label");
            go.transform.SetParent(parent, false);
            go.transform.position = position;
            var t = go.AddComponent<TextMeshPro>();
            t.fontSharedMaterial = Occluded.LabelText;
            t.text = text;
            t.fontSize = size;
            t.alignment = TextAlignmentOptions.Center;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.color = Palette.White;
            t.rectTransform.sizeDelta = new Vector2(1, 0.2f);
            return t;
        }

        public static void FaceHead(Transform t, bool upright = true)
        {
            var d = t.position - HeadPosition;
            if (upright) d.y = 0;
            if (d.sqrMagnitude > 1e-4f) t.rotation = Quaternion.LookRotation(d);
        }

        /// <summary>A point in front of the user, levelled to the horizon.</summary>
        public static Vector3 InFront(float distance, float right = 0, float height = -0.1f)
        {
            var f = Head.forward; f.y = 0;
            f = f.sqrMagnitude < 1e-3f ? Vector3.forward : f.normalized;
            return HeadPosition + f * distance + Vector3.Cross(Vector3.up, f) * right + Vector3.up * height;
        }
    }
}
