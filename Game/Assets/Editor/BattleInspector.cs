using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Fenghuo.Game.Core;
using Fenghuo.Game.Presentation;

[CustomEditor(typeof(FenghuoBootstrap))]
public class BattleInspector:Editor
{
    Editor settingsEditor;
    bool advanced;
    public override void OnInspectorGUI(){
        serializedObject.Update();
        var prop=serializedObject.FindProperty("settings");
        EditorGUILayout.PropertyField(prop,new GUIContent("战场参数"));
        serializedObject.ApplyModifiedProperties();
        var s=prop.objectReferenceValue as BattleSettings;
        if(s){
            EditorGUILayout.HelpBox($"手机直播  {s.Width} × {s.Height}    ·    3:4\n此资产在播放时修改也会保留。数值可实时调整，模型、材质与声音文件在下次播放时载入。",MessageType.Info);
            using(new EditorGUILayout.HorizontalScope()){
                if(GUILayout.Button("保存参数")){
                    EditorUtility.SetDirty(s);AssetDatabase.SaveAssets();
                }
                if(GUILayout.Button("复制参数与资源路径")){
                    var json=EditorJsonUtility.ToJson(s,true);
                    EditorGUIUtility.systemCopyBuffer=json;
                    var it=new SerializedObject(s).GetIterator();
                    while(it.NextVisible(true))if(it.propertyType==SerializedPropertyType.ObjectReference&&it.objectReferenceValue)
                        json+="\n"+it.name+" = "+AssetDatabase.GetAssetPath(it.objectReferenceValue);
                    EditorGUIUtility.systemCopyBuffer=json;
                    Debug.Log("已复制战场参数与资源路径");
                }
            }
            if(Application.isPlaying){
                var obj=(FenghuoBootstrap)target;
                using(new EditorGUILayout.HorizontalScope()){
                    var rig=obj.GetComponent<Fenghuo.Game.CameraRig.PortraitCameraRig>();
                    if(GUILayout.Button("全场"))rig?.ChooseShot(0);
                    if(GUILayout.Button("刀枪近景"))rig?.ChooseShot(1);
                    if(GUILayout.Button("弓手近景"))rig?.ChooseShot(2);
                    if(GUILayout.Button("跟骑兵"))rig?.ChooseShot(3);
                }
                if(GUILayout.Button("六种模式速览 / 停止  F6"))obj.GetComponent<ExercisePlayer>()?.All();
                using(new EditorGUILayout.HorizontalScope()){
                    if(GUILayout.Button("整局演武 / 停止"))obj.GetComponent<ExercisePlayer>()?.Toggle();
                    if(GUILayout.Button("礼物连播 / 停止"))obj.GetComponent<SiegeDirector>()?.ToggleReel();
                }
                var names=SiegeDirector.Names;
                for(int j=0;j<names.Length;j+=4)using(new EditorGUILayout.HorizontalScope()){
                    for(int i=j;i<j+4&&i<names.Length;i++){
                        string title=names[i]=="Thuglife"?"墨镜":names[i];
                        if(GUILayout.Button(title))obj.GetComponent<SiegeDirector>()?.Demo(i);
                    }
                }
            }
            CreateCachedEditor(s,null,ref settingsEditor);
            settingsEditor.OnInspectorGUI();
        }
        advanced=EditorGUILayout.Foldout(advanced,"服务与场景引用");
        if(advanced){
            serializedObject.Update();DrawPropertiesExcluding(serializedObject,"m_Script","settings");
            serializedObject.ApplyModifiedProperties();
        }
    }
    void OnDisable(){if(settingsEditor)DestroyImmediate(settingsEditor);}
}
