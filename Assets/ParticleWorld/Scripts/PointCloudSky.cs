using UnityEngine;

namespace ParticleWorld
{
    /// <summary>
    /// Optional sky for the particle world.
    ///   None     - plain background in the fog colour (the original look)
    ///   Gradient - top / horizon / bottom colours, by default taken from the source video
    ///   Hdri     - your own HDRI: an equirectangular (lat-long) .hdr / .exr texture, or a Cubemap
    /// The HDRI can be blurred (a real Gaussian blur, baked once on the GPU when settings change,
    /// so it costs nothing per frame) and muted (saturation, dim, haze) so the particles stand out.
    /// Match Fog To Sky sets the point clouds' fog colour to the sky's horizon, so distant
    /// particles melt into the sky behind them. Applies in edit mode too.
    /// </summary>
    [ExecuteAlways]
    [AddComponentMenu("Particle World/Point Cloud Sky")]
    public class PointCloudSky : MonoBehaviour
    {
        public const string ShaderName = "ParticleWorld/Sky";
        public const string MeasureShaderName = "Hidden/ParticleWorld/SkyEquirect";
        public const string BlurShaderName = "Hidden/ParticleWorld/SkyBlur";
        public const float MaxBlurDegrees = 15f;
        public enum Mode { None, Gradient, Hdri }

        [Tooltip("None = plain fog-coloured background, Gradient = colours from the video, Hdri = your own HDRI.")]
        public Mode mode = Mode.Gradient;

        [Header("HDRI")]
        [Tooltip("Equirectangular (2:1 lat-long) texture such as an imported .hdr/.exr, or a Cubemap.")]
        public Texture hdri;
        [Min(0f)] public float exposure = 1f;
        [Range(0f, 360f)] public float rotation = 0f;
        public Color tint = Color.white;

        [Header("HDRI: keep it in the background (so the particles stand out)")]
        [Tooltip("Smooth Gaussian blur. 0 = sharp, 1 = very soft (about 15 degrees).")]
        [Range(0f, 1f)] public float blurStrength = 0.35f;
        [Tooltip("1 = original colours, 0 = grey.")]
        [Range(0f, 1.5f)] public float saturation = 0.6f;
        [Tooltip("Darkens the HDRI. 0 = original brightness.")]
        [Range(0f, 1f)] public float dim = 0.5f;
        [Tooltip("Blends the HDRI towards its own horizon colour, like atmospheric haze. 0 = none.")]
        [Range(0f, 1f)] public float haze = 0.3f;

        [Header("Gradient")]
        [Tooltip("Use the sky / horizon / ground colours measured from the video (from the point cloud's scene file).")]
        public bool gradientFromVideo = true;
        public Color topColor = new Color(0.35f, 0.45f, 0.55f);
        public Color horizonColor = new Color(0.4f, 0.42f, 0.38f);
        public Color bottomColor = new Color(0.2f, 0.18f, 0.15f);
        [Tooltip("Lower = the horizon colour spreads further up and down.")]
        [Min(0.05f)] public float gradientSharpness = 0.6f;
        [Tooltip("Brightness of the gradient.")]
        [Min(0f)] public float gradientExposure = 1f;

        [Header("Fog")]
        [Tooltip("Set the point clouds' fog colour to the sky's horizon colour.")]
        public bool matchFogToSky = true;

        [Header("Targets (empty = automatic)")]
        [Tooltip("Camera whose background is switched between skybox and solid colour (empty = Main Camera).")]
        public Camera targetCamera;
        [Tooltip("Shader references, so builds include them (assigned automatically in the editor).")]
        public Shader skyShader;
        public Shader measureShader;
        public Shader blurShader;

        static readonly int SkyTexId = Shader.PropertyToID("_SkyTex");
        static readonly int SkyCubeId = Shader.PropertyToID("_SkyCube");
        static readonly int ExposureId = Shader.PropertyToID("_Exposure");
        static readonly int RotationId = Shader.PropertyToID("_Rotation");
        static readonly int TintId = Shader.PropertyToID("_Tint");
        static readonly int BlurId = Shader.PropertyToID("_Blur");
        static readonly int TopId = Shader.PropertyToID("_TopColor");
        static readonly int HorizonId = Shader.PropertyToID("_HorizonColor");
        static readonly int BottomId = Shader.PropertyToID("_BottomColor");
        static readonly int SharpnessId = Shader.PropertyToID("_GradientSharpness");
        static readonly int SaturationId = Shader.PropertyToID("_Saturation");
        static readonly int BrightnessId = Shader.PropertyToID("_Brightness");
        static readonly int HazeId = Shader.PropertyToID("_Haze");
        static readonly int HazeColorId = Shader.PropertyToID("_HazeColor");
        static readonly int SigmaId = Shader.PropertyToID("_Sigma");

        Material _material, _measureMaterial, _blurMaterial;
        RenderTexture _baked, _bakeTemp;
        int _appliedHash, _bakeHash;
        Color _horizonLinear = Color.gray;
        PointCloudRenderer _infoSource;
        float _nextInfoSearch;

        public Material Material => _material;
        /// <summary>The blurred HDRI currently shown (null when the sky uses the HDRI directly).</summary>
        public Texture BakedSky => _baked;
        /// <summary>Horizon colour of the current sky (linear), as used for the fog.</summary>
        public Color HorizonLinear => _horizonLinear;

        /// <summary>Background settings that let the particles stand out (the defaults).</summary>
        public void ApplyMutedPreset()
        {
            blurStrength = 0.35f; saturation = 0.6f; dim = 0.5f; haze = 0.3f;
            Refresh();
        }

        /// <summary>The HDRI as it is: sharp, original colours and brightness.</summary>
        public void ApplyRawPreset()
        {
            blurStrength = 0f; saturation = 1f; dim = 0f; haze = 0f;
            Refresh();
        }

        void OnEnable()
        {
            _appliedHash = _bakeHash = 0;
            Apply();
        }

        void OnDisable()
        {
            if (RenderSettings.skybox == _material && _material != null)
                RenderSettings.skybox = null;
            Destroy(ref _material);
            Destroy(ref _measureMaterial);
            Destroy(ref _blurMaterial);
            ReleaseBake();
        }

        static void Destroy(ref Material m)
        {
            if (m != null)
                DestroyImmediate(m);
            m = null;
        }

        void ReleaseBake()
        {
            if (_baked != null) { _baked.Release(); DestroyImmediate(_baked); }
            if (_bakeTemp != null) { _bakeTemp.Release(); DestroyImmediate(_bakeTemp); }
            _baked = _bakeTemp = null;
            _bakeHash = 0;
        }

        void OnValidate()
        {
            _appliedHash = 0;
            _nextInfoSearch = 0f;
        }

        /// <summary>Re-applies everything now (e.g. after changing settings from a script in the same frame).</summary>
        public void Refresh()
        {
            _appliedHash = _bakeHash = 0;
            _infoSource = null;
            _nextInfoSearch = 0f;   // look for the point cloud's colours again right away
            Apply();
        }

        void Update() => Apply();

        Camera Cam => targetCamera != null ? targetCamera : Camera.main;

        PointCloudSceneInfo SceneInfo()
        {
            if (_infoSource != null && _infoSource.isActiveAndEnabled && _infoSource.Info != null)
                return _infoSource.Info;
            if (Time.realtimeSinceStartup < _nextInfoSearch)   // don't search the scene every frame
                return null;
            _nextInfoSearch = Time.realtimeSinceStartup + 1f;
            _infoSource = null;
            foreach (var r in FindObjectsByType<PointCloudRenderer>(FindObjectsSortMode.None))
                if (r.isActiveAndEnabled && r.Info != null)
                {
                    _infoSource = r;
                    return r.Info;
                }
            return null;
        }

        void ResolveGradient(out Color top, out Color horizon, out Color bottom)
        {
            top = topColor;
            horizon = horizonColor;
            bottom = bottomColor;
            if (!gradientFromVideo)
                return;
            PointCloudSceneInfo info = SceneInfo();
            if (info == null)
                return;
            top = info.skyTopColor;
            horizon = info.fogColor;
            bottom = info.skyBottomColor;
        }

        int SettingsHash()
        {
            ResolveGradient(out Color t, out Color h, out Color b);
            var hc = new System.HashCode();   // generic Add: no boxing, no garbage per frame
            hc.Add(mode); hc.Add(hdri); hc.Add(exposure); hc.Add(rotation); hc.Add(tint);
            hc.Add(blurStrength); hc.Add(saturation); hc.Add(dim); hc.Add(haze);
            hc.Add(t); hc.Add(h); hc.Add(b); hc.Add(gradientSharpness); hc.Add(gradientExposure);
            hc.Add(matchFogToSky); hc.Add(Cam); hc.Add(hdri != null ? hdri.imageContentsHash : default);
            return hc.ToHashCode();
        }

        /// <summary>Applies the current settings (called automatically when anything changes).</summary>
        public void Apply()
        {
            int hash = SettingsHash();
            if (hash == _appliedHash && (mode == Mode.None || RenderSettings.skybox == _material))
                return;
            _appliedHash = hash;

            Camera cam = Cam;
            bool useSky = mode != Mode.None && EnsureMaterial(ref _material, ref skyShader, ShaderName, "Particle World Sky");
            if (!useSky)
            {
                if (RenderSettings.skybox == _material && _material != null)
                    RenderSettings.skybox = null;
                if (cam != null)
                    cam.clearFlags = CameraClearFlags.SolidColor;
                UpdateFog(false);
                return;
            }

            bool hdriMode = mode == Mode.Hdri && (hdri is Texture2D || hdri is Cubemap);
            if (mode == Mode.Hdri && !hdriMode)
                Debug.LogWarning("[PointCloudSky] Mode is Hdri but no HDRI texture or cubemap is assigned; showing the gradient.", this);

            ResolveGradient(out Color top, out Color horizon, out Color bottom);
            _material.SetColor(TopId, top);
            _material.SetColor(HorizonId, horizon);
            _material.SetColor(BottomId, bottom);
            _material.SetFloat(SharpnessId, gradientSharpness);
            _material.SetFloat(RotationId, rotation);
            _material.SetColor(TintId, hdriMode ? tint : Color.white);
            _material.SetFloat(ExposureId, hdriMode ? exposure : gradientExposure);
            _material.SetFloat(BlurId, 0f);
            // muting applies to the HDRI only; the video gradient is already soft
            _material.SetFloat(SaturationId, hdriMode ? saturation : 1f);
            _material.SetFloat(BrightnessId, hdriMode ? 1f - dim : 1f);
            _material.SetFloat(HazeId, 0f);

            Texture source = hdriMode ? hdri : null;
            if (hdriMode && blurStrength > 0.001f)
            {
                Texture baked = BakeBlurred();
                if (baked != null)
                    source = baked;   // blurred lat-long render texture
            }
            else
            {
                ReleaseBake();
            }
            SetKeyword("_SKY_HDRI_2D", source is Texture2D || source is RenderTexture);
            SetKeyword("_SKY_HDRI_CUBE", source is Cubemap);
            if (source is Cubemap) _material.SetTexture(SkyCubeId, source);
            else if (source != null) _material.SetTexture(SkyTexId, source);

            // horizon (after dimming / desaturating, before haze) = fog colour = haze colour
            _horizonLinear = MeasureHorizon();
            _material.SetVector(HazeColorId, _horizonLinear);
            _material.SetFloat(HazeId, hdriMode ? haze : 0f);

            RenderSettings.skybox = _material;
            if (cam != null)
                cam.clearFlags = CameraClearFlags.Skybox;
            UpdateFog(true);
        }

        void SetKeyword(string keyword, bool on)
        {
            if (on) _material.EnableKeyword(keyword);
            else _material.DisableKeyword(keyword);
        }

        static bool EnsureMaterial(ref Material material, ref Shader shader, string shaderName, string name)
        {
            if (material != null)
                return true;
            if (shader == null)
                shader = Shader.Find(shaderName);
            if (shader == null)
                return false;
            material = new Material(shader) { name = name + " (runtime)", hideFlags = HideFlags.DontSave };
            return true;
        }

        void UpdateFog(bool useSky)
        {
            if (!matchFogToSky)
                return;
            var renderers = FindObjectsByType<PointCloudRenderer>(FindObjectsSortMode.None);   // only when settings change
            Camera cam = Cam;
            if (!useSky)
            {
                foreach (var r in renderers)
                    r.useSceneFogColor = true;
                PointCloudSceneInfo info = SceneInfo();
                if (cam != null && info != null)
                    cam.backgroundColor = info.fogColor;
                return;
            }
            Color fog = _horizonLinear.gamma;
            float max = Mathf.Max(fog.r, Mathf.Max(fog.g, fog.b));
            if (max > 1f)
                fog /= max;               // keep the hue of very bright skies, cap the brightness
            fog.a = 1f;
            foreach (var r in renderers)
            {
                r.useSceneFogColor = false;
                r.fogColor = fog;
            }
            if (cam != null)
                cam.backgroundColor = fog;
        }

        /// <summary>Draws the sky (current settings) into a lat-long render texture.</summary>
        void DrawLatLong(RenderTexture target, bool raw)
        {
            _measureMaterial.CopyPropertiesFromMaterial(_material);
            _measureMaterial.shaderKeywords = _material.shaderKeywords;
            _measureMaterial.SetFloat(HazeId, 0f);
            if (raw)   // the HDRI exactly as imported, for baking (look settings are applied afterwards)
            {
                _measureMaterial.SetFloat(ExposureId, 1f);
                _measureMaterial.SetColor(TintId, Color.white);
                _measureMaterial.SetFloat(RotationId, 0f);
                _measureMaterial.SetFloat(SaturationId, 1f);
                _measureMaterial.SetFloat(BrightnessId, 1f);
            }
            Graphics.Blit(null, target, _measureMaterial, 0);
        }

        static RenderTexture MakeLatLong(int w, int h, string name)
        {
            var rt = new RenderTexture(new RenderTextureDescriptor(w, h, RenderTextureFormat.ARGBHalf, 0) { sRGB = false, useMipMap = false })
            {
                name = name,
                hideFlags = HideFlags.DontSave,
                wrapModeU = TextureWrapMode.Repeat,   // longitude wraps around
                wrapModeV = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            rt.Create();
            return rt;
        }

        /// <summary>Gaussian-blurred lat-long copy of the HDRI; re-baked only when the HDRI or blur changes.</summary>
        Texture BakeBlurred()
        {
            var hc = new System.HashCode();
            hc.Add(hdri); hc.Add(hdri.imageContentsHash); hc.Add(blurStrength);
            int hash = hc.ToHashCode();
            if (hash == _bakeHash && _baked != null && _baked.IsCreated())
                return _baked;
            if (!EnsureMaterial(ref _measureMaterial, ref measureShader, MeasureShaderName, "Particle World Sky bake")
                || !EnsureMaterial(ref _blurMaterial, ref blurShader, BlurShaderName, "Particle World Sky blur"))
                return null;

            float sigmaDeg = Mathf.Max(blurStrength * MaxBlurDegrees, 0.2f);
            // resolution follows the blur: ~8 pixels per sigma is plenty for a smooth result
            int w = Mathf.Clamp(Mathf.RoundToInt(360f / sigmaDeg * 8f / 64f) * 64, 256, 2048);
            int srcW = hdri is Texture2D t2 ? t2.width : hdri.width * 4;
            w = Mathf.Min(w, Mathf.Max(256, Mathf.NextPowerOfTwo(srcW)));
            int h = w / 2;
            if (_baked == null || _baked.width != w)
            {
                ReleaseBake();
                _baked = MakeLatLong(w, h, "Particle World Sky (blurred)");
                _bakeTemp = MakeLatLong(w, h, "Particle World Sky (blur temp)");
            }

            // keyword for the source type, then draw the raw HDRI into lat-long
            SetKeyword("_SKY_HDRI_2D", hdri is Texture2D);
            SetKeyword("_SKY_HDRI_CUBE", hdri is Cubemap);
            if (hdri is Cubemap) _material.SetTexture(SkyCubeId, hdri);
            else _material.SetTexture(SkyTexId, hdri);
            DrawLatLong(_baked, raw: true);

            _blurMaterial.SetFloat(SigmaId, sigmaDeg / 360f);   // horizontal: uv.x spans 360 degrees
            Graphics.Blit(_baked, _bakeTemp, _blurMaterial, 0);
            _blurMaterial.SetFloat(SigmaId, sigmaDeg / 180f);   // vertical: uv.y spans 180 degrees
            Graphics.Blit(_bakeTemp, _baked, _blurMaterial, 1);
            _bakeHash = hash;
            return _baked;
        }

        /// <summary>Renders the sky into a small lat-long image and averages the band around the horizon (linear colour).</summary>
        Color MeasureHorizon()
        {
            if (!EnsureMaterial(ref _measureMaterial, ref measureShader, MeasureShaderName, "Particle World Sky bake"))
                return Color.gray;
            const int w = 64, h = 32;
            var rt = RenderTexture.GetTemporary(new RenderTextureDescriptor(w, h, RenderTextureFormat.ARGBHalf, 0) { sRGB = false });
            var prev = RenderTexture.active;
            DrawLatLong(rt, raw: false);
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGBAHalf, false, true);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);

            Color sum = Color.black;
            int n = 0;
            for (int y = h / 2 - 3; y < h / 2 + 3; y++)   // about +-17 degrees around the horizon
                for (int x = 0; x < w; x++)
                {
                    sum += tex.GetPixel(x, y);
                    n++;
                }
            DestroyImmediate(tex);
            Color avg = sum / Mathf.Max(n, 1);
            avg.a = 1f;
            return avg;
        }
    }
}
