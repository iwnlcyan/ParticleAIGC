using System;
using System.Collections.Generic;
using UnityEngine;

namespace ParticleWorld
{
    public enum MotionBlockType
    {
        Force = 0,          // velocity += force * dt              (VFX Graph: Force, Absolute)
        AddVelocity = 1,    // velocity += value each frame        (VFX Graph: Add Velocity in Update)
        SetVelocity = 2,    // velocity = value                    (VFX Graph: Set Velocity in Update)
        LinearDrag = 3,     // velocity slows down over time       (VFX Graph: Linear Drag)
        Turbulence = 4,     // smooth noise force field            (VFX Graph: Turbulence)
        Attractor = 5,      // pull towards / push from a point
        ReturnHome = 6,     // spring back to the original position
        LimitSpeed = 7,     // clamp speed
    }

    public enum MotionSpace
    {
        World,      // vector is in world space
        Local,      // vector is in the point cloud's local space
        Reference,  // vector is in the Reference transform's space (rotate that object to steer)
    }

    /// <summary>Optional extra step of the particle update (VFX Graph style), applied after the flow.</summary>
    [Serializable]
    public class MotionBlock
    {
        [Tooltip("Name, for finding this block from scripts (PointCloudMotion.GetBlock).")]
        public string label = "Block";
        public bool enabled = true;
        public MotionBlockType type = MotionBlockType.Force;

        [Tooltip("Force (m/s²), velocity (m/s), or attractor position (m), depending on the block type.")]
        public Vector3 vector = new Vector3(0.5f, 0f, 0f);
        public MotionSpace space = MotionSpace.World;
        [Tooltip("Reference space: vector is rotated by this object. Attractor: this object's position is used.")]
        public Transform reference;

        [Tooltip("Force/Turbulence: blend velocity towards the target with Drag instead of adding to it (VFX Graph Relative mode).")]
        public bool relative;
        [Tooltip("Linear Drag strength, or how fast Relative mode reaches the target (1/s).")]
        [Min(0f)] public float drag = 1f;

        [Tooltip("Turbulence: strength (m/s² or m/s in Relative mode). Attractor: strength (m/s², negative pushes away).")]
        public float intensity = 1f;
        [Tooltip("Turbulence: noise frequency (1/m); higher = smaller swirls.")]
        [Min(0.001f)] public float frequency = 0.5f;
        [Range(1, 3)] public int octaves = 1;
        [Tooltip("Turbulence: how fast the noise field changes over time.")]
        public float scrollSpeed = 0.3f;
        [Tooltip("Attractor: reach in metres (0 = everywhere).")]
        [Min(0f)] public float radius = 0f;

        [Tooltip("Return Home: spring strength (1/s²).")]
        [Min(0f)] public float stiffness = 4f;
        [Tooltip("Return Home: damping (1/s). About 2 x sqrt(stiffness) returns without overshoot.")]
        [Min(0f)] public float damping = 4f;
        [Tooltip("Limit Speed: maximum speed (m/s).")]
        [Min(0f)] public float maxSpeed = 2f;

        [Tooltip("Per-particle random scale of this block's effect, between (1 - randomness) and 1.")]
        [Range(0f, 1f)] public float randomness = 0f;

        public Vector3 WorldVector(Transform cloud) => ToWorld(vector, space, reference, cloud);

        public static Vector3 ToWorld(Vector3 v, MotionSpace space, Transform reference, Transform cloud)
        {
            switch (space)
            {
                case MotionSpace.Local: return cloud.TransformDirection(v);
                case MotionSpace.Reference: return reference != null ? reference.TransformDirection(v) : v;
                default: return v;
            }
        }
    }

    /// <summary>
    /// Moves the particles of a PointCloudRenderer with one main control: Speed (m/s) along Direction.
    /// Speed 0 = calm: particles ease back to their original spots and only shimmer slightly.
    /// Speed above 0: particles flow that way, fade out after travelling Travel Distance and reappear
    /// at their original spots, so the scene keeps streaming but stays recognisable.
    /// Simulated on the GPU once per particle per frame, only for the particles drawn; runs live
    /// in the Scene view outside Play mode. Speed and Direction can be set from scripts or Timeline.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(PointCloudRenderer))]
    [AddComponentMenu("Particle World/Point Cloud Motion")]
    public class PointCloudMotion : MonoBehaviour
    {
        public const string ComputePath = "Assets/ParticleWorld/Shaders/PointCloudMotion.compute";
        public const int MaxBlocks = 16;
        const int StateStride = 44;   // float3 offset + float3 velocity + float spawnAge + float visible + 6 half swing values
        const float CalmSpeed = 0.05f; // below this speed (m/s) particles start drifting back home
        const float TurbulencePush = 5f;       // push (m/s²) at Turbulence 1, Speed 1
        const float TurbulenceRandomPush = 0.4f; // random part of the swing, relative to the push
        const float TurbulenceInPlacePush = 1f;  // with no Direction, the random part is the whole swing

        public ComputeShader compute;

        [Header("Flow: the main control")]
        [Tooltip("How fast particles move, m/s. 0 = calm: particles stay at (or drift back to) their original spots.")]
        [Range(0f, 5f)] public float speed = 0f;
        [Tooltip("Which way they move (length is ignored). (0,0,0) = no travel: with Speed and Turbulence above 0, particles swing in place.")]
        public Vector3 direction = Vector3.right;
        [Tooltip("World / Local (the point cloud's axes) / Reference (rotate the Reference object to steer).")]
        public MotionSpace space = MotionSpace.World;
        public Transform reference;
        [Tooltip("How quickly particles pick up or lose speed (1/s). Higher = snappier.")]
        [Min(0.01f)] public float response = 2f;
        [Tooltip("Per-particle variety in speed (0 = all identical).")]
        [Range(0f, 1f)] public float speedVariation = 0.5f;

        [Header("Turbulence: particles swing with gusts and spring back")]
        [Tooltip("How strongly particles swing, scaled by Speed (0 = no swing; at Speed 0 there is none).")]
        [Range(0f, 2f)] public float turbulence = 0.3f;
        [Tooltip("Size of the patches that swing together, in 1/m (higher = smaller patches).")]
        [Min(0.001f)] public float turbulenceFrequency = 0.5f;
        [Tooltip("How fast the swing pattern moves through the scene.")]
        [Min(0f)] public float turbulenceSpeed = 0.5f;
        [Tooltip("How much gusts vary the push (0 = steady, 1 = from calm to double).")]
        [Range(0f, 1f)] public float turbulenceGustStrength = 0.5f;
        [Tooltip("Gusts per second.")]
        [Min(0f)] public float turbulenceGustFrequency = 0.25f;
        [Tooltip("Distance between gust fronts in metres.")]
        [Min(0.1f)] public float turbulenceGustWavelength = 8f;
        [Tooltip("How hard particles are pulled back, 1/s². Lower = wider, slower swing.")]
        [Min(0.1f)] public float turbulenceStiffness = 6f;
        [Tooltip("How quickly the swinging dies down, 1/s. Lower = keeps swinging longer.")]
        [Min(0f)] public float turbulenceDamping = 2.5f;
        [Tooltip("Particles never swing further than this (metres).")]
        [Min(0.01f)] public float turbulenceMaxOffset = 1.5f;
        [Tooltip("Height (m) above ground where particles swing fully; lower ones are anchored.")]
        [Min(0.01f)] public float turbulenceAnchorHeight = 1.5f;
        [Tooltip("How much particles on the ground swing (0 = fixed, 1 = as much as the canopy).")]
        [Range(0f, 1f)] public float turbulenceGroundMobility = 0.15f;
        [Tooltip("Random per-particle variety in how much each one swings.")]
        [Range(0f, 1f)] public float turbulenceVariation = 0.5f;

        [Header("Travel: particles reappear at home after this distance")]
        [Tooltip("Metres a particle travels before fading out and reappearing at its original spot.")]
        [Min(0.1f)] public float travelDistance = 3f;
        [Tooltip("Per-particle variety in travel distance, so they don't all reappear together.")]
        [Range(0f, 1f)] public float travelVariation = 0.6f;
        [Tooltip("Fraction of the travel distance after which a particle starts fading out.")]
        [Range(0f, 0.95f)] public float fadeOutStart = 0.6f;
        [Tooltip("Seconds a reappeared particle takes to fade in.")]
        [Min(0f)] public float fadeInTime = 0.4f;

        [Header("Calm: when Speed is near 0")]
        [Tooltip("Seconds for drifted particles to settle back home after the flow stops.")]
        [Min(0.05f)] public float returnTime = 1.5f;
        [Tooltip("Gentle shimmer around home when calm, in metres (0 = perfectly still).")]
        [Min(0f)] public float idleAmplitude = 0.01f;

        [Header("Playback")]
        public bool simulate = true;
        [Tooltip("Animate in the Scene/Game view outside Play mode.")]
        public bool simulateInEditMode = true;
        [Min(0f)] public float timeScale = 1f;

        [Header("Extra blocks (optional, VFX Graph style, applied after the flow)")]
        public List<MotionBlock> extraBlocks = new List<MotionBlock>();

        static readonly int PointsId = Shader.PropertyToID("_Points");
        static readonly int StateId = Shader.PropertyToID("_State");
        static readonly int CountId = Shader.PropertyToID("_Count");
        static readonly int ObjectToWorldId = Shader.PropertyToID("_ObjectToWorld");
        static readonly int SimTimeId = Shader.PropertyToID("_SimTime");
        static readonly int DeltaTimeId = Shader.PropertyToID("_DeltaTime");
        static readonly int FlowId = Shader.PropertyToID("_Flow");
        static readonly int FlowParamsId = Shader.PropertyToID("_FlowParams");
        static readonly int CalmId = Shader.PropertyToID("_Calm");
        static readonly int TravelId = Shader.PropertyToID("_Travel");
        static readonly int TurbulenceSpeedId = Shader.PropertyToID("_TurbulenceSpeed");
        static readonly int SwingId = Shader.PropertyToID("_Swing");
        static readonly int SwingDirectionId = Shader.PropertyToID("_SwingDirection");
        static readonly int SwingGustId = Shader.PropertyToID("_SwingGust");
        static readonly int SwingShapeId = Shader.PropertyToID("_SwingShape");
        static readonly int SwingTravelId = Shader.PropertyToID("_SwingTravel");
        static readonly int BlockCountId = Shader.PropertyToID("_BlockCount");
        static readonly int Block0Id = Shader.PropertyToID("_Block0");
        static readonly int Block1Id = Shader.PropertyToID("_Block1");
        static readonly int Block2Id = Shader.PropertyToID("_Block2");

        readonly Vector4[] _b0 = new Vector4[MaxBlocks];
        readonly Vector4[] _b1 = new Vector4[MaxBlocks];
        readonly Vector4[] _b2 = new Vector4[MaxBlocks];

        PointCloudRenderer _renderer;
        GraphicsBuffer _state;
        GraphicsBuffer _boundPoints;
        int _kClear = -1, _kStep = -1;
        float _simTime;
        float _quietTime;
        Vector3 _swingTravel;   // accumulated, so changing Speed doesn't make the swing pattern jump
        float _swingEvolve;     // same, for the in-place swing (zero Direction)
        double _lastEditorTime;

        public GraphicsBuffer State => _state;

        /// <summary>The flow velocity in world space (Direction x Speed), m/s.</summary>
        public Vector3 WorldVelocity => WorldDirection * speed;

        /// <summary>Unit flow direction in world space; zero when Direction is (0,0,0).</summary>
        Vector3 WorldDirection
        {
            get
            {
                Vector3 d = MotionBlock.ToWorld(direction, space, reference, transform);
                return d.sqrMagnitude > 1e-8f ? d.normalized : Vector3.zero;
            }
        }

        /// <summary>Sets Speed and Direction from one world-space velocity (zero = calm).</summary>
        public void SetWorldVelocity(Vector3 velocity)
        {
            speed = velocity.magnitude;
            if (speed > 1e-6f)
            {
                space = MotionSpace.World;
                direction = velocity / speed;
            }
        }

        /// <summary>First extra block with this label (null if none).</summary>
        public MotionBlock GetBlock(string label) => extraBlocks.Find(b => b != null && b.label == label);

        void Reset()
        {
#if UNITY_EDITOR
            compute = UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>(ComputePath);
#endif
        }

        void OnEnable()
        {
            _renderer = GetComponent<PointCloudRenderer>();
#if UNITY_EDITOR
            if (compute == null)
                Reset();
            UnityEditor.EditorApplication.update += EditorTick;
#endif
        }

        void OnDisable()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.update -= EditorTick;
#endif
            if (_renderer != null)
                _renderer.SetMotionState(null);
            ReleaseState();
        }

        void ReleaseState()
        {
            _state?.Release();
            _state = null;
            _boundPoints = null;
        }

        void Update()
        {
            if (Application.isPlaying && simulate)
                Step(Time.deltaTime);
        }

#if UNITY_EDITOR
        void EditorTick()
        {
            if (Application.isPlaying || !simulate || !simulateInEditMode || this == null || !isActiveAndEnabled)
                return;
            double now = UnityEditor.EditorApplication.timeSinceStartup;
            float dt = (float)(now - _lastEditorTime);
            if (dt < 1f / 60f)
                return;
            _lastEditorTime = now;
            if (Step(dt))
            {
                UnityEditor.SceneView.RepaintAll();
                UnityEditor.EditorApplication.QueuePlayerLoopUpdate();   // refresh the Game view too
            }
        }
#endif

        /// <summary>Puts every particle back at its original position, at rest.</summary>
        [ContextMenu("Reset Particles")]
        public void ResetMotion()
        {
            if (_state == null || compute == null || _kClear < 0)
                return;
            compute.SetInt(CountId, _state.count);
            compute.SetBuffer(_kClear, StateId, _state);
            compute.Dispatch(_kClear, (_state.count + 63) / 64, 1, 1);
            _quietTime = 0f;
        }

        int PackBlocks()
        {
            int n = 0;
            for (int i = 0; i < extraBlocks.Count && n < MaxBlocks; i++)
            {
                MotionBlock b = extraBlocks[i];
                if (b == null || !b.enabled)
                    continue;
                Vector3 v = b.WorldVector(transform);
                Vector4 b1 = Vector4.zero, b2 = Vector4.zero;
                switch (b.type)
                {
                    case MotionBlockType.Force:
                    case MotionBlockType.AddVelocity:
                    case MotionBlockType.SetVelocity:
                        b1 = new Vector4(v.x, v.y, v.z, b.drag);
                        break;
                    case MotionBlockType.LinearDrag:
                        b1 = new Vector4(0f, 0f, 0f, b.drag);
                        break;
                    case MotionBlockType.Turbulence:
                        b1 = new Vector4(b.frequency, Mathf.Clamp(b.octaves, 1, 3), b.scrollSpeed, b.intensity);
                        b2 = new Vector4(b.drag, 0f, 0f, 0f);
                        break;
                    case MotionBlockType.Attractor:
                        Vector3 p = b.reference != null ? b.reference.position
                                  : b.space == MotionSpace.Local ? transform.TransformPoint(b.vector) : b.vector;
                        b1 = new Vector4(p.x, p.y, p.z, b.intensity);
                        b2 = new Vector4(b.radius, 0f, 0f, 0f);
                        break;
                    case MotionBlockType.ReturnHome:
                        b1 = new Vector4(0f, 0f, 0f, b.stiffness);
                        b2 = new Vector4(b.damping, 0f, 0f, 0f);
                        break;
                    case MotionBlockType.LimitSpeed:
                        b1 = new Vector4(0f, 0f, 0f, b.maxSpeed);
                        break;
                }
                _b0[n] = new Vector4((int)b.type, b.relative ? 1f : 0f, b.randomness, 0f);
                _b1[n] = b1;
                _b2[n] = b2;
                n++;
            }
            return n;
        }

        /// <summary>Advances the simulation by dt seconds (scaled by Time Scale). Returns false if nothing ran.</summary>
        public bool Step(float dt)
        {
            if (compute == null || _renderer == null)
                return false;
            GraphicsBuffer points = _renderer.PointsBuffer;
            if (points == null)
            {
                ReleaseState();
                _renderer.SetMotionState(null);
                return false;
            }
            if (_kStep < 0)
            {
                _kClear = compute.FindKernel("Clear");
                _kStep = compute.FindKernel("Step");
            }
            if (_state == null || _boundPoints != points || _state.count != points.count)
            {
                ReleaseState();
                _state = new GraphicsBuffer(GraphicsBuffer.Target.Structured, points.count, StateStride) { name = "PointCloud motion state" };
                _boundPoints = points;
                ResetMotion();
            }
            _renderer.SetMotionState(_state, travelDistance + turbulenceMaxOffset + 0.5f);

            Vector3 swingDirection = WorldDirection;
            Vector3 flow = swingDirection * speed;
            float swingPush = TurbulencePush * turbulence * speed;   // works with or without a Direction

            int nBlocks = PackBlocks();
            // no flow, no swing, no shimmer and no extra blocks: once everything has settled, stop paying for it
            if (flow.sqrMagnitude <= 0f && swingPush <= 0f && idleAmplitude <= 0f && nBlocks == 0)
            {
                _quietTime += dt;
                float settleTime = Mathf.Max(3f * returnTime, 12f / Mathf.Max(turbulenceDamping, 0.2f)) + 1f;
                if (_quietTime > settleTime)
                    return false;
            }
            else
            {
                _quietTime = 0f;
            }

            int count = _renderer.DrawCount;
            if (count <= 0)
                return false;
            dt = Mathf.Clamp(dt, 0f, 1f / 20f) * timeScale;
            _simTime += dt;

            // calm depends on actual travel: a zero Direction brings drifted particles home at any Speed
            float calm = 1f - Mathf.Clamp01(flow.magnitude / CalmSpeed);
            float omega = 6f / returnTime;                    // critically damped spring settling in ~returnTime
            float stiffnessHome = omega * omega;
            bool swingInPlace = swingDirection == Vector3.zero;
            if (swingInPlace)
                _swingEvolve += swingPush * turbulenceSpeed * dt;
            else
                _swingTravel += swingDirection * (swingPush * turbulenceSpeed * dt);

            compute.SetInt(CountId, count);
            compute.SetMatrix(ObjectToWorldId, transform.localToWorldMatrix);
            compute.SetFloat(SimTimeId, _simTime);
            compute.SetFloat(DeltaTimeId, dt);
            compute.SetVector(FlowId, new Vector4(flow.x, flow.y, flow.z, speed));
            compute.SetVector(FlowParamsId, new Vector4(response, speedVariation, 0f, turbulenceFrequency));
            compute.SetVector(SwingId, new Vector4(swingPush, turbulenceStiffness, turbulenceDamping, turbulenceMaxOffset));
            compute.SetVector(SwingDirectionId, new Vector4(swingDirection.x, swingDirection.y, swingDirection.z,
                                                            swingInPlace ? TurbulenceInPlacePush : TurbulenceRandomPush));
            compute.SetVector(SwingGustId, new Vector4(turbulenceGustStrength, turbulenceGustFrequency, 1f / turbulenceGustWavelength, 0f));
            compute.SetVector(SwingShapeId, new Vector4(turbulenceAnchorHeight, turbulenceGroundMobility, turbulenceVariation, _swingEvolve));
            compute.SetVector(SwingTravelId, _swingTravel);
            compute.SetVector(CalmId, new Vector4(calm, stiffnessHome, 2f * omega, idleAmplitude * stiffnessHome));
            compute.SetVector(TravelId, new Vector4(travelDistance, travelVariation, fadeInTime, Mathf.Min(fadeOutStart, 0.95f)));
            compute.SetFloat(TurbulenceSpeedId, turbulenceSpeed);
            compute.SetInt(BlockCountId, nBlocks);
            compute.SetVectorArray(Block0Id, _b0);
            compute.SetVectorArray(Block1Id, _b1);
            compute.SetVectorArray(Block2Id, _b2);
            compute.SetBuffer(_kStep, PointsId, points);
            compute.SetBuffer(_kStep, StateId, _state);
            compute.Dispatch(_kStep, (count + 63) / 64, 1, 1);
            return true;
        }
    }
}
