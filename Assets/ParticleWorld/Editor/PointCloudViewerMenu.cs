using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ParticleWorld.EditorTools
{
    /// <summary>
    /// Tools > Particle World > Open In Viewer Scene: select a point-cloud folder (or its
    /// .bytes / .json) in the Project window, and this builds/opens Assets/Scenes/PointCloudViewer.unity
    /// with the cloud, a camera at the recorded spawn point, and the Scene view moved there too.
    /// </summary>
    public static class PointCloudViewerMenu
    {
        public const string ViewerScenePath = "Assets/Scenes/PointCloudViewer.unity";
        public const string MaterialPath = "Assets/ParticleWorld/Materials/PointCloudDisc.mat";

        [MenuItem("Tools/Particle World/Open Selected Point Cloud In Viewer Scene", false, 10)]
        [MenuItem("Assets/Particle World/Open In Viewer Scene", false, 2000)]
        static void OpenSelected()
        {
            if (!TryFindFiles(Selection.activeObject, out string points, out string json))
            {
                EditorUtility.DisplayDialog("Particle World",
                    "Select a point-cloud folder (Assets/PointClouds/<name>) or its _points.bytes file first.", "OK");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            SetupViewer(points, json);
        }

        [MenuItem("Tools/Particle World/Open Selected Point Cloud In Viewer Scene", true)]
        [MenuItem("Assets/Particle World/Open In Viewer Scene", true)]
        static bool OpenSelectedValidate() => TryFindFiles(Selection.activeObject, out _, out _);

        [MenuItem("Tools/Particle World/Move Scene View To Spawn Point", false, 11)]
        static void SceneViewToSpawn()
        {
            var r = Object.FindFirstObjectByType<PointCloudRenderer>();
            var sv = SceneView.lastActiveSceneView;
            if (r == null || sv == null)
                return;
            GetSpawn(r, out Vector3 pos, out Quaternion rot);
            var tmp = new GameObject("tmp") { hideFlags = HideFlags.HideAndDontSave };
            tmp.transform.SetPositionAndRotation(r.transform.TransformPoint(pos), r.transform.rotation * rot);
            sv.AlignViewToObject(tmp.transform);
            Object.DestroyImmediate(tmp);
            sv.Repaint();
        }

        /// <summary>Finds &lt;name&gt;_points.bytes and &lt;name&gt;_scene.json from a selected folder or file.</summary>
        public static bool TryFindFiles(Object selected, out string pointsPath, out string jsonPath)
        {
            pointsPath = jsonPath = null;
            if (selected == null)
                return false;
            string path = AssetDatabase.GetAssetPath(selected);
            if (string.IsNullOrEmpty(path))
                return false;
            string folder = AssetDatabase.IsValidFolder(path) ? path : Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                return false;
            pointsPath = Directory.GetFiles(folder, "*_points.bytes").Select(p => p.Replace('\\', '/')).FirstOrDefault();
            jsonPath = Directory.GetFiles(folder, "*_scene.json").Select(p => p.Replace('\\', '/')).FirstOrDefault();
            return pointsPath != null;
        }

        /// <summary>Opens (or creates) the viewer scene and shows the given point cloud in it.</summary>
        public static PointCloudRenderer SetupViewer(string pointsPath, string jsonPath)
        {
            Scene scene = File.Exists(ViewerScenePath)
                ? EditorSceneManager.OpenScene(ViewerScenePath, OpenSceneMode.Single)
                : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            Camera cam = Object.FindFirstObjectByType<Camera>();
            if (cam == null)
            {
                var camGo = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener)) { tag = "MainCamera" };
                cam = camGo.GetComponent<Camera>();
            }
            if (cam.GetComponent<FlyCamera>() == null)
                cam.gameObject.AddComponent<FlyCamera>();

            var renderer = Object.FindFirstObjectByType<PointCloudRenderer>();
            if (renderer == null)
                renderer = new GameObject("Point Cloud", typeof(PointCloudRenderer)).GetComponent<PointCloudRenderer>();
            renderer.points = AssetDatabase.LoadAssetAtPath<TextAsset>(pointsPath);
            renderer.sceneInfo = jsonPath != null ? AssetDatabase.LoadAssetAtPath<TextAsset>(jsonPath) : null;
            renderer.material = GetOrCreateMaterial();
            renderer.Reload();
            PointCloudSceneInfo info = renderer.Info;
            renderer.gameObject.name = "Point Cloud - " + (info?.name ?? Path.GetFileNameWithoutExtension(pointsPath));

            var motion = renderer.GetComponent<PointCloudMotion>();
            if (motion == null)
                motion = renderer.gameObject.AddComponent<PointCloudMotion>();
            if (motion.compute == null)
                motion.compute = AssetDatabase.LoadAssetAtPath<ComputeShader>(PointCloudMotion.ComputePath);

            // Player rig on the ground under the spawn point, camera at eye height inside it:
            // the same layout as an XR Origin, so the Quest rig can replace it later.
            Transform rig = cam.transform.parent;
            if (rig == null)
            {
                rig = new GameObject("Player Rig").transform;
                cam.transform.SetParent(rig, false);
            }
            GetSpawn(renderer, out Vector3 pos, out Quaternion rot);
            rig.SetPositionAndRotation(renderer.transform.TransformPoint(new Vector3(pos.x, 0f, pos.z)),
                                       renderer.transform.rotation * rot);
            cam.transform.localPosition = new Vector3(0f, pos.y, 0f);
            cam.transform.localRotation = Quaternion.identity;

            // remove the "Wind" object an earlier version of this menu created (that script is gone)
            foreach (var zone in Object.FindObjectsByType<WindZone>(FindObjectsSortMode.None))
                if (zone.gameObject.name == "Wind")
                    Object.DestroyImmediate(zone.gameObject);

            cam.fieldOfView = 60f;
            cam.nearClipPlane = 0.03f;
            cam.farClipPlane = Mathf.Max(100f, (info?.sceneDepth ?? 50f) * 3f);
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = info != null ? info.fogColor : new Color(0.3f, 0.32f, 0.3f);

            PointCloudSky sky = EnsureSky(cam);
            sky.Refresh();   // sets the camera background / skybox and matches the fog

            var sv = SceneView.lastActiveSceneView;
            if (sv != null)
            {
                sv.AlignViewToObject(cam.transform);
                sv.Repaint();
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ViewerScenePath);
            Selection.activeGameObject = renderer.gameObject;
            return renderer;
        }

        /// <summary>Finds the scene's PointCloudSky, or adds a "Sky" object with one (gradient from the video).</summary>
        public static PointCloudSky EnsureSky(Camera cam)
        {
            var sky = Object.FindFirstObjectByType<PointCloudSky>();
            if (sky == null)
            {
                sky = new GameObject("Sky", typeof(PointCloudSky)).GetComponent<PointCloudSky>();
                Undo.RegisterCreatedObjectUndo(sky.gameObject, "Add Sky");
            }
            if (sky.skyShader == null)
                sky.skyShader = Shader.Find(PointCloudSky.ShaderName);
            if (sky.measureShader == null)
                sky.measureShader = Shader.Find(PointCloudSky.MeasureShaderName);
            if (sky.blurShader == null)
                sky.blurShader = Shader.Find(PointCloudSky.BlurShaderName);
            if (sky.targetCamera == null)
                sky.targetCamera = cam != null ? cam : Camera.main;
            return sky;
        }

        [MenuItem("Tools/Particle World/Add Sky To Scene", false, 12)]
        static void AddSky()
        {
            PointCloudSky sky = EnsureSky(Camera.main);
            sky.Refresh();
            Selection.activeGameObject = sky.gameObject;
            EditorSceneManager.MarkSceneDirty(sky.gameObject.scene);
        }

        [MenuItem("Assets/Particle World/Use As Sky", false, 2001)]
        static void UseAsSky()
        {
            var tex = Selection.activeObject as Texture;
            PointCloudSky sky = EnsureSky(Camera.main);
            Undo.RecordObject(sky, "Use As Sky");
            sky.hdri = tex;
            sky.mode = PointCloudSky.Mode.Hdri;
            sky.Refresh();
            Selection.activeGameObject = sky.gameObject;
            EditorSceneManager.MarkSceneDirty(sky.gameObject.scene);
            SceneView.RepaintAll();
        }

        [MenuItem("Assets/Particle World/Use As Sky", true)]
        static bool UseAsSkyValidate() => Selection.activeObject is Texture2D || Selection.activeObject is Cubemap;

        static void GetSpawn(PointCloudRenderer r, out Vector3 pos, out Quaternion rot)
        {
            PointCloudSceneInfo info = r.Info;
            pos = info != null ? info.spawnPosition : new Vector3(0f, 1.6f, 0f);
            Vector3 fwd = info != null ? Vector3.ProjectOnPlane(info.spawnForward, Vector3.up) : Vector3.forward;
            rot = Quaternion.LookRotation(fwd.sqrMagnitude > 1e-6f ? fwd.normalized : Vector3.forward, Vector3.up);
        }

        static Material GetOrCreateMaterial()
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (mat != null)
                return mat;
            Shader shader = Shader.Find(PointCloudRenderer.ShaderName);
            if (shader == null)
                return null;   // renderer falls back to an in-memory material
            Directory.CreateDirectory(Path.GetDirectoryName(MaterialPath));
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, MaterialPath);
            AssetDatabase.SaveAssets();
            return mat;
        }
    }

    [CustomEditor(typeof(PointCloudRenderer))]
    class PointCloudRendererEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            var r = (PointCloudRenderer)target;
            if (!string.IsNullOrEmpty(r.LoadError))
            {
                EditorGUILayout.HelpBox(r.LoadError, MessageType.Error);
            }
            else if (r.LoadedCount > 0)
            {
                PointCloudSceneInfo i = r.Info;
                string text = $"{r.LoadedCount:N0} points loaded, disc size {r.EffectivePointSize * 100f:0.##} cm";
                if (i != null)
                    text += $"\nScene {i.sceneWidth:0.#} m wide x {i.sceneDepth:0.#} m deep, camera path {i.pathLength:0.#} m" +
                            $"\nSource: {i.sourceVideo} ({i.framesUsed} frames)\nLevelling: {i.levelMethod}";
                EditorGUILayout.HelpBox(text, MessageType.Info);
            }
            DrawDefaultInspector();
            EditorGUILayout.Space();
            if (GUILayout.Button("Reload Data"))
                r.Reload();
        }
    }
}
