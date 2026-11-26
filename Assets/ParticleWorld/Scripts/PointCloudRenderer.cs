using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace ParticleWorld
{
    /// <summary>Metadata written by scripts/video_to_unity.py (&lt;name&gt;_scene.json).</summary>
    [Serializable]
    public class PointCloudSceneInfo
    {
        public string format;
        public int version;
        public int count;
        public int stride;
        public string name;
        public string sourceVideo;
        public int framesUsed;
        public float eyeHeight;
        public string levelMethod;
        public float tiltCorrectionDeg;
        public Vector3 boundsMin;
        public Vector3 boundsMax;
        public Vector3 spawnPosition;
        public Vector3 spawnForward;
        public float[] cameraPath;
        public float sceneWidth;
        public float sceneDepth;
        public float pathLength;
        public float pointSize;
        public float fogNear;
        public float fogFar;
        public Color fogColor;
        public Color skyTopColor;
        public Color skyBottomColor;
    }

    /// <summary>
    /// Draws a VGGT point cloud as camera-facing discs with one procedural draw call.
    /// Points live in a GraphicsBuffer (16 bytes each); the vertex shader expands each into
    /// a quad. Runs in edit mode too, so the cloud shows in the Scene view.
    /// </summary>
    [ExecuteAlways]
    [AddComponentMenu("Particle World/Point Cloud Renderer")]
    public class PointCloudRenderer : MonoBehaviour
    {
        public const uint Magic = 0x43505750; // "PWPC"
        public const string ShaderName = "ParticleWorld/PointCloudDisc";

        [Header("Data (from scripts/video_to_unity.py)")]
        [Tooltip("<name>_points.bytes")]
        public TextAsset points;
        [Tooltip("<name>_scene.json (optional, supplies sizes, fog and bounds)")]
        public TextAsset sceneInfo;

        [Header("Drawing")]
        [Tooltip("0 = draw all points. The file is shuffled, so any prefix is an even sample.")]
        [Min(0)] public int maxPoints = 0;
        [Tooltip("Leave empty to use a material made from the ParticleWorld/PointCloudDisc shader.")]
        public Material material;
        [Tooltip("Disc diameter in metres. 0 = value from the scene file.")]
        [Min(0)] public float pointSize = 0f;
        [Tooltip("Random per-point size variation (0.375 matches the web version's 0.5-1.1 range).")]
        [Range(0f, 1f)] public float sizeJitter = 0.375f;
        [Tooltip("Discs never shrink below this many pixels across (stops far points shimmering away).")]
        [Min(0)] public float minPixelSize = 1.0f;
        [Tooltip("Distance (m) where discs vanish (x) and reach full size (y), so walking through points doesn't flash big squares.")]
        public Vector2 nearFade = new Vector2(0.15f, 0.8f);

        [Header("Depth fog (0 = value from the scene file)")]
        public bool fog = true;
        [Min(0)] public float fogNear = 0f;
        [Min(0)] public float fogFar = 0f;
        [Range(0f, 1f)] public float fogMax = 0.78f;
        public bool useSceneFogColor = true;
        public Color fogColor = new Color(0.35f, 0.37f, 0.33f);

        public PointCloudSceneInfo Info => _info;
        public int LoadedCount => _count;
        public string LoadError => _error;
        /// <summary>GPU buffer of the loaded points (null until loaded).</summary>
        public GraphicsBuffer PointsBuffer => _buffer;
        /// <summary>Number of points drawn (and simulated): Max Points, or all.</summary>
        public int DrawCount => maxPoints > 0 ? Mathf.Min(maxPoints, _count) : _count;

        /// <summary>
        /// Per-particle state written by PointCloudMotion (null = particles stay at home):
        /// offset from home and visibility. boundsPadding: extra metres around the cloud where
        /// moving particles may still be drawn.
        /// </summary>
        public void SetMotionState(GraphicsBuffer state, float boundsPadding = 0f)
        {
            _motionState = state;
            _motionPadding = state != null ? boundsPadding : 0f;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct PointData
        {
            public Vector3 position;
            public uint rgba;
        }

        static readonly int PointsId = Shader.PropertyToID("_Points");
        static readonly int ObjectToWorldId = Shader.PropertyToID("_PointsObjectToWorld");
        static readonly int SizeId = Shader.PropertyToID("_PointSize");
        static readonly int JitterId = Shader.PropertyToID("_SizeJitter");
        static readonly int MinPixelId = Shader.PropertyToID("_MinPixelSize");
        static readonly int NearFadeId = Shader.PropertyToID("_NearFade");
        static readonly int FogParamsId = Shader.PropertyToID("_FogParams");
        static readonly int FogColorId = Shader.PropertyToID("_FogColorLinear");
        static readonly int MotionStateId = Shader.PropertyToID("_MotionState");
        static readonly int MotionEnabledId = Shader.PropertyToID("_MotionEnabled");
        const int MotionStride = 44;   // must match MotionState in the shaders

        GraphicsBuffer _buffer;
        GraphicsBuffer _motionState;
        float _motionPadding;
        GraphicsBuffer _noMotion;   // 1-element placeholder so the shader always has a buffer bound
        int _count;
        Bounds _localBounds;
        PointCloudSceneInfo _info;
        string _error;
        TextAsset _loadedPoints, _loadedInfo;
        Material _defaultMaterial;
        MaterialPropertyBlock _props;

        void OnEnable()
        {
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            Reload();
        }

        void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            ReleaseBuffer();
            _noMotion?.Release();
            _noMotion = null;
            if (_defaultMaterial != null)
            {
                DestroyImmediate(_defaultMaterial);
                _defaultMaterial = null;
            }
        }

        /// <summary>Re-reads the data files (called automatically when they change).</summary>
        public void Reload()
        {
            ReleaseBuffer();
            _error = null;
            _info = null;
            _loadedPoints = points;
            _loadedInfo = sceneInfo;

            if (sceneInfo != null)
            {
                try { _info = JsonUtility.FromJson<PointCloudSceneInfo>(sceneInfo.text); }
                catch (Exception e) { _error = $"Could not parse {sceneInfo.name}: {e.Message}"; }
            }
            if (points == null)
                return;

            NativeArray<byte> raw = points.GetData<byte>();
            if (raw.Length < 32 || raw.Length % 16 != 0)
            {
                _error = $"{points.name} is not a point file (size {raw.Length} bytes).";
                return;
            }
            NativeArray<uint> header = raw.GetSubArray(0, 16).Reinterpret<uint>(1);
            if (header[0] != Magic || header[1] != 1 || header[3] != 16)
            {
                _error = $"{points.name}: unknown header (expected PWPC v1, stride 16). Re-export with video_to_unity.py.";
                return;
            }
            NativeArray<PointData> all = raw.Reinterpret<PointData>(1);
            int count = (int)Mathf.Min(header[2], all.Length - 1);
            if (count <= 0)
            {
                _error = $"{points.name} contains no points.";
                return;
            }

            _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, count, 16) { name = $"PointCloud {points.name}" };
            _buffer.SetData(all, 1, 0, count);   // element 0 is the header
            _count = count;

            if (_info != null && _info.boundsMax != _info.boundsMin)
            {
                _localBounds = new Bounds();
                _localBounds.SetMinMax(_info.boundsMin, _info.boundsMax);
            }
            else
            {
                Vector3 lo = Vector3.positiveInfinity, hi = Vector3.negativeInfinity;
                for (int i = 1; i <= count; i++)
                {
                    lo = Vector3.Min(lo, all[i].position);
                    hi = Vector3.Max(hi, all[i].position);
                }
                _localBounds = new Bounds();
                _localBounds.SetMinMax(lo, hi);
            }
            _localBounds.Expand(0.5f);
        }

        void ReleaseBuffer()
        {
            _buffer?.Release();
            _buffer = null;
            _count = 0;
        }

        Material GetMaterial()
        {
            if (material != null)
                return material;
            if (_defaultMaterial == null)
            {
                var shader = Shader.Find(ShaderName);
                if (shader == null)
                    return null;
                _defaultMaterial = new Material(shader) { name = "PointCloudDisc (auto)", hideFlags = HideFlags.HideAndDontSave };
            }
            return _defaultMaterial;
        }

        public Bounds WorldBounds
        {
            get
            {
                Matrix4x4 m = transform.localToWorldMatrix;
                Vector3 c = _localBounds.center, e = _localBounds.extents;
                var b = new Bounds(m.MultiplyPoint3x4(c), Vector3.zero);
                for (int i = 0; i < 8; i++)
                {
                    var corner = c + Vector3.Scale(e, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    b.Encapsulate(m.MultiplyPoint3x4(corner));
                }
                b.Expand(2f * _motionPadding);
                return b;
            }
        }

        public float EffectivePointSize => pointSize > 0f ? pointSize : (_info != null && _info.pointSize > 0f ? _info.pointSize : 0.02f);

        void OnBeginCameraRendering(ScriptableRenderContext context, Camera cam)
        {
            if (!isActiveAndEnabled || cam.cameraType == CameraType.Preview || cam.cameraType == CameraType.Reflection)
                return;
            if ((cam.cullingMask & (1 << gameObject.layer)) == 0)
                return;
            if (_loadedPoints != points || _loadedInfo != sceneInfo)
                Reload();
            if (_buffer == null)
                return;
            Material mat = GetMaterial();
            if (mat == null)
                return;

            float near = fogNear > 0f ? fogNear : (_info != null && _info.fogNear > 0f ? _info.fogNear : 15f);
            float far = fogFar > 0f ? fogFar : (_info != null && _info.fogFar > 0f ? _info.fogFar : 45f);
            Color fc = useSceneFogColor && _info != null ? _info.fogColor : fogColor;
            fc.a = 1f;
            if (QualitySettings.activeColorSpace == ColorSpace.Linear)
                fc = fc.linear;

            _props ??= new MaterialPropertyBlock();
            _props.SetBuffer(PointsId, _buffer);
            _props.SetMatrix(ObjectToWorldId, transform.localToWorldMatrix);
            _props.SetFloat(SizeId, EffectivePointSize * transform.lossyScale.x);
            _props.SetFloat(JitterId, sizeJitter);
            _props.SetFloat(MinPixelId, minPixelSize);
            _props.SetVector(NearFadeId, new Vector4(nearFade.x, Mathf.Max(nearFade.y, nearFade.x + 1e-3f), 0f, 0f));
            _props.SetVector(FogParamsId, new Vector4(near, Mathf.Max(far, near + 1e-3f), fogMax, fog ? 1f : 0f));
            _props.SetVector(FogColorId, fc);

            int n = DrawCount;
            bool moving = _motionState != null && _motionState.IsValid() && _motionState.count >= n && _motionState.stride == MotionStride;
            if (!moving && _noMotion == null)
                _noMotion = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1, MotionStride) { name = "PointCloud no-motion" };
            _props.SetBuffer(MotionStateId, moving ? _motionState : _noMotion);
            _props.SetFloat(MotionEnabledId, moving ? 1f : 0f);            var rp = new RenderParams(mat)
            {
                camera = cam,
                worldBounds = WorldBounds,
                matProps = _props,
                layer = gameObject.layer,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
            };
            Graphics.RenderPrimitives(rp, MeshTopology.Triangles, n * 6, 1);
        }

        void OnDrawGizmosSelected()
        {
            if (_buffer == null)
                return;
            Gizmos.color = new Color(1f, 0.8f, 0.2f, 0.6f);
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawWireCube(_localBounds.center, _localBounds.size);
            if (_info?.cameraPath != null && _info.cameraPath.Length >= 6)
            {
                Gizmos.color = Color.red;
                var p = _info.cameraPath;
                for (int i = 3; i + 2 < p.Length; i += 3)
                    Gizmos.DrawLine(new Vector3(p[i - 3], p[i - 2], p[i - 1]), new Vector3(p[i], p[i + 1], p[i + 2]));
            }
        }
    }
}
