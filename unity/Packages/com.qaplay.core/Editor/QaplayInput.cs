using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;

namespace Qaplay.Editor
{
    /// <summary>
    /// qaplay의 탭이 게임에 전달되려면 갖춰져 있어야 하는 입력 설정을 보고 고친다(설정 화면의 시작하기가 쓴다).
    /// qaplay는 Input System의 가상 터치스크린에 터치를 넣는다. 그래서 프로젝트가 새 입력을 읽어야 하고(Active Input Handling),
    /// uGUI는 EventSystem의 입력 모듈이 InputSystemUIInputModule이어야 한다.
    /// </summary>
    public static class QaplayInput
    {
        /// <summary>지금 컴파일된 코드가 새 입력을 쓰는지. 설정을 바꿔도 에디터를 다시 시작해야 바뀐다.</summary>
#if ENABLE_INPUT_SYSTEM
        public const bool Compiled = true;
#else
        public const bool Compiled = false;
#endif

        // Project Settings > Player > Active Input Handling: 0은 옛 Input Manager, 1은 Input System, 2는 둘 다
        static SerializedProperty Handling()
        {
            PlayerSettings[] settings = Resources.FindObjectsOfTypeAll<PlayerSettings>();
            return settings.Length == 0 ? null : new SerializedObject(settings[0]).FindProperty("activeInputHandler");
        }

        /// <summary>프로젝트의 설정이 새 입력을 켜 두었는지(둘 다 포함). 켜 두었는데 Compiled가 false면 에디터를 다시 시작해야 한다.</summary>
        public static bool TurnedOn
        {
            get
            {
                SerializedProperty handling = Handling();
                return handling != null && handling.intValue != 0;
            }
        }

        /// <summary>새 입력을 켠다. 옛 입력을 쓰는 코드가 깨지지 않게 "둘 다"로 둔다. 에디터를 다시 시작해야 적용된다.</summary>
        public static void TurnOn()
        {
            SerializedProperty handling = Handling();
            if (handling == null || handling.intValue != 0) return;
            handling.intValue = 2;
            handling.serializedObject.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
        }

        /// <summary>에디터를 다시 시작한다(같은 프로젝트를 다시 연다). 바뀐 씬은 저장할지 먼저 묻는다.</summary>
        public static void Restart()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorApplication.OpenProject(System.IO.Directory.GetCurrentDirectory());
        }

        /// <summary>열려 있는 씬의 EventSystem 가운데 새 입력을 읽는 모듈(InputSystemUIInputModule)이 없는 것들.</summary>
        public static List<EventSystem> OldEventSystems()
        {
            var old = new List<EventSystem>();
            foreach (EventSystem eventSystem in Object.FindObjectsByType<EventSystem>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (eventSystem.GetComponent<InputSystemUIInputModule>() == null) old.Add(eventSystem);
            return old;
        }

        /// <summary>그 EventSystem들의 입력 모듈을 InputSystemUIInputModule로 바꾼다(되돌리기 가능). 씬은 저장하지 않는다.</summary>
        public static void Replace(List<EventSystem> eventSystems)
        {
            foreach (EventSystem eventSystem in eventSystems)
            {
                foreach (BaseInputModule module in eventSystem.GetComponents<BaseInputModule>())
                    Undo.DestroyObjectImmediate(module);
                Undo.AddComponent<InputSystemUIInputModule>(eventSystem.gameObject);
                EditorSceneManager.MarkSceneDirty(eventSystem.gameObject.scene);
            }
        }
    }
}
