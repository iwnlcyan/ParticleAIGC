using UnityEditor;
using UnityEngine;

namespace ParticleWorld.EditorTools
{
    [CustomEditor(typeof(PointCloudSky))]
    class PointCloudSkyEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            var sky = (PointCloudSky)target;
            if (sky.mode == PointCloudSky.Mode.Hdri)
            {
                if (sky.hdri == null)
                {
                    EditorGUILayout.HelpBox("Assign an HDRI below, or right-click a .hdr/.exr in the Project window > Particle World > Use As Sky.", MessageType.Info);
                }
                else if (sky.hdri is Texture2D t2)
                {
                    float aspect = (float)t2.width / Mathf.Max(1, t2.height);
                    if (Mathf.Abs(aspect - 2f) > 0.1f)
                        EditorGUILayout.HelpBox($"This texture is {t2.width}x{t2.height}. An HDRI sky should be equirectangular (2:1). " +
                                                "If it is a cubemap layout, set Texture Shape = Cube in its import settings.", MessageType.Warning);
                    if (Mathf.Max(t2.width, t2.height) > 2048)
                        EditorGUILayout.HelpBox("For Quest, add an Android override with Max Size 2048 in this texture's import settings " +
                                                "(a large uncompressed HDR texture costs a lot of memory on the headset).", MessageType.None);
                }
            }
            if (sky.mode == PointCloudSky.Mode.Hdri)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(new GUIContent("Muted (particles stand out)", "Blur, desaturate, dim and haze the HDRI")))
                    {
                        Undo.RecordObject(sky, "Muted sky");
                        sky.ApplyMutedPreset();
                        SceneView.RepaintAll();
                    }
                    if (GUILayout.Button(new GUIContent("Raw HDRI", "Sharp, original colours and brightness")))
                    {
                        Undo.RecordObject(sky, "Raw sky");
                        sky.ApplyRawPreset();
                        SceneView.RepaintAll();
                    }
                }
                EditorGUILayout.Space();
            }
            DrawDefaultInspector();
            EditorGUILayout.Space();
            if (GUILayout.Button("Apply Now"))
            {
                sky.Refresh();
                SceneView.RepaintAll();
            }
        }
    }
}
