using UnityEditor;
using UnityEngine;

namespace DiceNote
{
    [CustomEditor(typeof(AugmentDefinition))]
    internal sealed class AugmentDefinitionEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            Field("id", "고유 ID");
            Field("displayName", "이름");
            Field("description", "설명");
            Field("family", "유형");
            Field("icon", "아이콘");
            Field("appearsInDraft", "후보 등장");
            var effectProperty = serializedObject.FindProperty("effect");
            AugmentEffect effect = (AugmentEffect)effectProperty.enumValueIndex;
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.PropertyField(effectProperty, new GUIContent("판정 로직"));

            if (effect == AugmentEffect.Center || effect == AugmentEffect.Border)
            {
                Field("points", "추가 점수 단위");
                Field("cap", "최대 추가 점수");
            }
            else
            {
                Field("uses", "최대 사용 횟수");
                Field("minimumDie", "최소 주사위 눈");
                Field("maximumDie", "최대 주사위 눈");
            }
            if (effect <= AugmentEffect.Steady || effect == AugmentEffect.Lucky || effect == AugmentEffect.Balance ||
                effect == AugmentEffect.Carry || effect == AugmentEffect.Patch)
                Field("bonus", "추가량");
            if (effect == AugmentEffect.Infiltrate || effect == AugmentEffect.Focus ||
                effect == AugmentEffect.Eraser || effect == AugmentEffect.Retake)
                Field("attack", "공격 가능량");
            if (effect == AugmentEffect.Breakthrough)
                Field("bonus", "강탈에 필요한 점령량");
            if (effect == AugmentEffect.DefenseLine || effect == AugmentEffect.SafeZone)
                Field("protect", "보호 가능량");
            if (effect >= AugmentEffect.DefenseLine && effect <= AugmentEffect.SafeZone)
                Field("duration", "보호 지속 라운드");
            if (effect == AugmentEffect.ReinforcedReclaim || effect == AugmentEffect.LastReclaim)
                Field("bonus", "재개척 점령량");

            serializedObject.ApplyModifiedProperties();
        }

        private void Field(string name, string label)
        {
            SerializedProperty property = serializedObject.FindProperty(name);
            EditorGUILayout.PropertyField(property, new GUIContent(label, property.tooltip));
        }
    }
}
