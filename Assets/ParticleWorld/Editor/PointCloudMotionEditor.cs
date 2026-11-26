using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace ParticleWorld.EditorTools
{
    /// <summary>Draws a MotionBlock like a VFX Graph block: header with on/off, then only the fields its type uses.</summary>
    [CustomPropertyDrawer(typeof(MotionBlock))]
    class MotionBlockDrawer : PropertyDrawer
    {
        static float Spacing => EditorGUIUtility.standardVerticalSpacing;

        static List<(string field, string text)> Fields(SerializedProperty p)
        {
            var type = (MotionBlockType)p.FindPropertyRelative("type").enumValueIndex;
            bool relative = p.FindPropertyRelative("relative").boolValue;
            bool useReference = p.FindPropertyRelative("space").enumValueIndex == (int)MotionSpace.Reference;
            bool hasTarget = p.FindPropertyRelative("reference").objectReferenceValue != null;

            var f = new List<(string, string)> { ("label", "Name"), ("type", "Block") };
            void Vector(string text)
            {
                f.Add(("vector", text));
                f.Add(("space", "Space"));
                if (useReference)
                    f.Add(("reference", "Reference"));
            }
            switch (type)
            {
                case MotionBlockType.Force:
                    Vector(relative ? "Target velocity (m/s)" : "Force (m/s²)");
                    f.Add(("relative", "Relative"));
                    if (relative) f.Add(("drag", "Drag (1/s)"));
                    f.Add(("randomness", "Randomness"));
                    break;
                case MotionBlockType.AddVelocity:
                    Vector("Velocity added per frame");
                    f.Add(("randomness", "Randomness"));
                    break;
                case MotionBlockType.SetVelocity:
                    Vector("Velocity (m/s)");
                    f.Add(("randomness", "Randomness"));
                    break;
                case MotionBlockType.LinearDrag:
                    f.Add(("drag", "Drag (1/s)"));
                    break;
                case MotionBlockType.Turbulence:
                    f.Add(("intensity", relative ? "Intensity (m/s)" : "Intensity (m/s²)"));
                    f.Add(("frequency", "Frequency (1/m)"));
                    f.Add(("octaves", "Octaves"));
                    f.Add(("scrollSpeed", "Scroll speed"));
                    f.Add(("relative", "Relative"));
                    if (relative) f.Add(("drag", "Drag (1/s)"));
                    f.Add(("randomness", "Randomness"));
                    break;
                case MotionBlockType.Attractor:
                    f.Add(("reference", "Target object"));
                    if (!hasTarget)
                    {
                        f.Add(("vector", "Position (m)"));
                        f.Add(("space", "Space"));
                    }
                    f.Add(("intensity", "Strength (m/s², − pushes)"));
                    f.Add(("radius", "Radius (0 = everywhere)"));
                    f.Add(("randomness", "Randomness"));
                    break;
                case MotionBlockType.ReturnHome:
                    f.Add(("stiffness", "Stiffness (1/s²)"));
                    f.Add(("damping", "Damping (1/s)"));
                    break;
                case MotionBlockType.LimitSpeed:
                    f.Add(("maxSpeed", "Max speed (m/s)"));
                    break;
            }
            return f;
        }

        public override float GetPropertyHeight(SerializedProperty p, GUIContent label)
        {
            float h = EditorGUIUtility.singleLineHeight + Spacing;
            if (!p.isExpanded)
                return h;
            foreach (var (field, _) in Fields(p))
                h += EditorGUI.GetPropertyHeight(p.FindPropertyRelative(field), true) + Spacing;
            return h;
        }

        public override void OnGUI(Rect pos, SerializedProperty p, GUIContent label)
        {
            EditorGUI.BeginProperty(pos, label, p);
            var typeProp = p.FindPropertyRelative("type");
            var enabled = p.FindPropertyRelative("enabled");
            string typeName = typeProp.enumValueIndex >= 0 ? ObjectNames.NicifyVariableName(typeProp.enumNames[typeProp.enumValueIndex]) : "?";
            string title = $"{p.FindPropertyRelative("label").stringValue}   ({typeName}){(enabled.boolValue ? "" : "   - off")}";

            var line = new Rect(pos.x, pos.y, pos.width, EditorGUIUtility.singleLineHeight);
            p.isExpanded = EditorGUI.Foldout(new Rect(line.x, line.y, line.width - 22f, line.height), p.isExpanded, title, true);
            enabled.boolValue = EditorGUI.Toggle(new Rect(line.xMax - 18f, line.y, 18f, line.height), enabled.boolValue);

            if (p.isExpanded)
            {
                EditorGUI.indentLevel++;
                float y = line.y + line.height + Spacing;
                foreach (var (field, text) in Fields(p))
                {
                    var fp = p.FindPropertyRelative(field);
                    float h = EditorGUI.GetPropertyHeight(fp, true);
                    EditorGUI.PropertyField(new Rect(pos.x, y, pos.width, h), fp, new GUIContent(text, fp.tooltip), true);
                    y += h + Spacing;
                }
                EditorGUI.indentLevel--;
            }
            EditorGUI.EndProperty();
        }
    }

    [CustomEditor(typeof(PointCloudMotion))]
    class PointCloudMotionEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            var m = (PointCloudMotion)target;
            if (m.compute == null)
                EditorGUILayout.HelpBox($"Compute shader missing: assign {PointCloudMotion.ComputePath}.", MessageType.Error);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(m.simulate ? "Pause" : "Play"))
                {
                    Undo.RecordObject(m, m.simulate ? "Pause particles" : "Play particles");
                    m.simulate = !m.simulate;
                }
                if (GUILayout.Button("Reset Particles"))
                {
                    m.ResetMotion();
                    SceneView.RepaintAll();
                }
            }
            EditorGUILayout.Space();
            DrawDefaultInspector();
        }
    }
}
