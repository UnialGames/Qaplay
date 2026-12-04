using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Qaplay.Agent
{
    /// <summary>
    /// 게임이 시작될 때 UI 어댑터들을 시작하고(이미지 잔상 감시를 건다), 프레임마다 돌린다. 불러오는 이미지가 없는 동안에는 하는 일이 없다.
    /// 어댑터들은 그보다 먼저(SubsystemRegistration) 스스로 등록되어 있다. 서버에 따로 넘긴 UI의 어댑터는 서버가 Watch로 더한다.
    /// </summary>
    static class GhostWatch
    {
        // 돌리는 어댑터들. 이름이 같은 어댑터는 같은 기록(Shared)을 세므로 한 번만 돌린다
        static readonly List<IUiAdapter> s_Adapters = new List<IUiAdapter>();

        // 게임 코드가 처음 이미지를 불러오기 전에 걸려 있어야 하므로 씬을 읽기 전에 시작한다
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Start()
        {
            // 에디터에서 도메인을 다시 읽지 않고 Play를 다시 시작하면 앞 Play의 것이 남아 있다
            s_Adapters.Clear();
            Watch(UiSystem.Registered);
            AgentHost.Run(EveryFrame());
        }

        /// <summary>그 UI의 어댑터들을 시작하고 프레임마다 돌린다. 이미 도는 어댑터(같은 이름)는 그대로 둔다.</summary>
        public static void Watch(UiSystem ui)
        {
            foreach (IUiAdapter adapter in ui.Adapters)
            {
                if (s_Adapters.Exists(a => a.Name == adapter.Name)) continue;
                adapter.Start();
                s_Adapters.Add(adapter);
            }
        }

        static IEnumerator EveryFrame()
        {
            while (true)
            {
                foreach (IUiAdapter adapter in s_Adapters) adapter.Tick();
                yield return null;
            }
        }
    }
}
