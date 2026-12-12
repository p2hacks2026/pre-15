using UnityEditor;
using UnityEngine;

/// <summary>管理参照の具象型を選び、条件とグループをInspectorで組み立てる。</summary>
[CustomEditor(typeof(Gimmick))]
public sealed class GimmickConditionInspector : Editor
{
    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        DrawPropertiesExcluding(serializedObject, "_conditionRoot");
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("条件ツリー", EditorStyles.boldLabel);
        SerializedProperty root = serializedObject.FindProperty("_conditionRoot");
        if (root.managedReferenceValue == null)
        {
            EditorGUILayout.HelpBox("未設定時は移行前のコンポーネント条件を使います。", MessageType.Info);
            using (new EditorGUI.DisabledScope(Application.isPlaying))
            {
                if (GUILayout.Button("発話条件を作成")) Replace(root, new GimmickSpeechCondition());
                if (GUILayout.Button("タイミング条件を作成")) Replace(root, new GimmickTimingCondition());
                if (GUILayout.Button("同時発話条件を作成")) Replace(root, new GimmickSimultaneousCondition());
                if (GUILayout.Button("進捗減少条件を作成")) Replace(root, new GimmickDecayCondition());
                if (GUILayout.Button("役割募集条件を作成")) Replace(root, new GimmickRoleCondition());
                if (GUILayout.Button("条件グループを作成")) Replace(root, new GimmickConditionGroup());
                if (GUILayout.Button("順序条件を作成")) Replace(root, new GimmickSequenceCondition());
                if (GUILayout.Button("OR条件を作成")) Replace(root, new GimmickOrCondition());
                if (GUILayout.Button("並行条件を作成")) Replace(root, new GimmickParallelCondition());
            }
        }
        else
        {
            using (new EditorGUI.DisabledScope(Application.isPlaying))
            {
                int index = 0;
                DrawNode(root, 0, ref index);
                if (GUILayout.Button("ツリーを解除して旧条件に戻す") &&
                    EditorUtility.DisplayDialog("条件ツリーの解除", "新しい条件設定を削除しますか？", "解除", "キャンセル"))
                    Replace(root, null);
            }
            EditorGUILayout.HelpBox("ツリー設定時は同じオブジェクトの旧条件コンポーネントを判定に使いません。", MessageType.Info);
        }
        serializedObject.ApplyModifiedProperties();
        var gimmick = (Gimmick)target;
        if (gimmick.HasConditionTree &&
            !GimmickConditionEvaluator.TryFlatten(gimmick.ConditionRoot, out _, out string error))
            EditorGUILayout.HelpBox(error, MessageType.Warning);
        else if (gimmick.HasConditionTree &&
            !GimmickRoleCondition.ValidateRoles(gimmick.ConditionRoot, GimmickConditionNode.MaxPeople, out string roleError))
            EditorGUILayout.HelpBox(roleError, MessageType.Warning);
    }

    private void DrawNode(SerializedProperty property, int depth, ref int index)
    {
        if (depth >= GimmickNodeProgress.MaxNodes || index >= GimmickNodeProgress.MaxNodes)
        {
            EditorGUILayout.HelpBox("条件は全体で32個までです。", MessageType.Warning);
            return;
        }
        object value = property.managedReferenceValue;
        if (value == null)
        {
            if (GUILayout.Button("発話条件を設定")) Replace(property, new GimmickSpeechCondition());
            if (GUILayout.Button("タイミング条件を設定")) Replace(property, new GimmickTimingCondition());
            if (GUILayout.Button("同時発話条件を設定")) Replace(property, new GimmickSimultaneousCondition());
            if (GUILayout.Button("進捗減少条件を設定")) Replace(property, new GimmickDecayCondition());
            if (GUILayout.Button("役割募集条件を設定")) Replace(property, new GimmickRoleCondition());
            if (GUILayout.Button("グループを設定")) Replace(property, new GimmickConditionGroup());
            if (GUILayout.Button("順序条件を設定")) Replace(property, new GimmickSequenceCondition());
            if (GUILayout.Button("OR条件を設定")) Replace(property, new GimmickOrCondition());
            if (GUILayout.Button("並行条件を設定")) Replace(property, new GimmickParallelCondition());
            return;
        }
        int id = index++;
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            EditorGUILayout.LabelField("条件 " + id + " / " + GetConditionTypeLabel(value),
                EditorStyles.boldLabel);
            if (value is GimmickRoleCondition)
            {
                Field(property, "_role", "役割名");
                Field(property, "_maxMembers", "募集人数");
            }
            else if (value is GimmickDecayCondition)
            {
                Field(property, "_targetProgress", "成立に必要な進捗");
                Field(property, "_increaseAmount", "発話1回の増加量");
                Field(property, "_decayPerSecond", "1秒あたりの減少量");
                Field(property, "_delaySeconds", "減少開始までの猶予 (秒)");
                Field(property, "_requiresMaintenance", "成立後も維持する");
            }
            else if (value is GimmickParallelCondition)
                Field(property, "_holdSeconds", "全条件の同時成立維持時間 (秒)");
            else if (value is GimmickSimultaneousCondition)
                Field(property, "_windowSeconds", "許容時間差 (秒)");
            else Field(property, "_requiredCount", "必要回数 (0: 上限なし)");
            if (!(value is GimmickDecayCondition)) Field(property, "_requiresContinuousInput", "連続入力");
            Field(property, "_timeLimitSeconds", "制限時間 (秒)");
            if (!(value is GimmickRoleCondition) && !(value is GimmickParallelCondition))
            {
                Field(property, "_peopleMode", "必要人数の決め方");
                if (property.FindPropertyRelative("_peopleMode").enumValueIndex == (int)PeopleRequirement.Specified)
                    Field(property, "_requiredPeople", "必要人数");
            }
            if (value is GimmickSequenceCondition)
                Field(property, "_maxInputIntervalSeconds", "最大発話間隔 (秒・0: 制限なし)");
            if (value is GimmickTimingCondition)
            {
                Field(property, "_periodSeconds", "受付周期 (秒)");
                Field(property, "_windowSeconds", "受付時間 (秒)");
                Field(property, "_initialDelaySeconds", "初回待機 (秒)");
            }
            if (value is GimmickSpeechCondition)
            {
                Field(property, "_word", "言葉 (空: 不問)");
                Field(property, "_speakerMode", "担当者");
                var mode = property.FindPropertyRelative("_speakerMode");
                if (mode.enumValueIndex == (int)GimmickSpeechCondition.SpeakerMode.Color)
                    Field(property, "_requiredColor", "担当色");
                else if (mode.enumValueIndex >= (int)GimmickSpeechCondition.SpeakerMode.CallWord)
                    Field(property, "_speakerKey", "呼びかけ語・役割");
                Field(property, "_volume", "声量");
                Field(property, "_position", "列の位置");
            }
            else if (value is GimmickConditionGroup)
            {
                var children = property.FindPropertyRelative("_children");
                for (int i = 0; i < children.arraySize; i++)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField("子条件 " + (i + 1), EditorStyles.miniLabel);
                        if (value is GimmickSequenceCondition)
                        {
                            using (new EditorGUI.DisabledScope(i == 0))
                                if (GUILayout.Button("上", GUILayout.Width(32)))
                                { children.MoveArrayElement(i, i - 1); ApplyAndRefresh(); }
                            using (new EditorGUI.DisabledScope(i == children.arraySize - 1))
                                if (GUILayout.Button("下", GUILayout.Width(32)))
                                { children.MoveArrayElement(i, i + 1); ApplyAndRefresh(); }
                        }
                        if (GUILayout.Button("削除", GUILayout.Width(52)))
                        {
                            int before = children.arraySize;
                            children.DeleteArrayElementAtIndex(i);
                            if (children.arraySize == before) children.DeleteArrayElementAtIndex(i);
                            ApplyAndRefresh();
                        }
                    }
                    DrawNode(children.GetArrayElementAtIndex(i), depth + 1, ref index);
                }
                if (GUILayout.Button("発話条件を追加")) Add(children, new GimmickSpeechCondition());
                if (GUILayout.Button("タイミング条件を追加")) Add(children, new GimmickTimingCondition());
                if (GUILayout.Button("同時発話条件を追加")) Add(children, new GimmickSimultaneousCondition());
                if (GUILayout.Button("進捗減少条件を追加")) Add(children, new GimmickDecayCondition());
                if (GUILayout.Button("役割募集条件を追加")) Add(children, new GimmickRoleCondition());
                if (GUILayout.Button("グループを追加")) Add(children, new GimmickConditionGroup());
                if (GUILayout.Button("順序条件を追加")) Add(children, new GimmickSequenceCondition());
                if (GUILayout.Button("OR条件を追加")) Add(children, new GimmickOrCondition());
                if (GUILayout.Button("並行条件を追加")) Add(children, new GimmickParallelCondition());
            }
            else
            {
                EditorGUILayout.PropertyField(property, true);
            }
        }
    }

    private static void Field(SerializedProperty node, string name, string label)
    {
        var field = node.FindPropertyRelative(name);
        if (field != null) EditorGUILayout.PropertyField(field, new GUIContent(label));
    }

    private void Replace(SerializedProperty property, GimmickConditionNode value)
    {
        property.managedReferenceValue = value;
        ApplyAndRefresh();
    }

    private void Add(SerializedProperty list, GimmickConditionNode value)
    {
        int index = list.arraySize;
        list.InsertArrayElementAtIndex(index);
        list.GetArrayElementAtIndex(index).managedReferenceValue = value;
        ApplyAndRefresh();
    }

    private void ApplyAndRefresh()
    {
        serializedObject.ApplyModifiedProperties();
        GUIUtility.ExitGUI();
    }

    private static string GetConditionTypeLabel(object value) => value switch
    {
        GimmickSequenceCondition => "順序 (Sequence)",
        GimmickOrCondition => "グループ (OR)",
        GimmickParallelCondition => "並行条件",
        GimmickConditionGroup => "グループ (AND)",
        GimmickRoleCondition => "役割募集条件",
        GimmickDecayCondition => "進捗減少条件",
        GimmickTimingCondition => "タイミング条件",
        GimmickSimultaneousCondition => "同時発話条件",
        _ => "発話条件"
    };
}
