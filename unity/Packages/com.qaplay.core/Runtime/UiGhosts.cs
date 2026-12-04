using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Qaplay
{
    /// <summary>잔상이 보인 이미지 하나. 프로토콜의 모양으로는 ToData가 바꾼다(protocol/README.md의 ghosting).</summary>
    public sealed class GhostImage
    {
        public string path, picture;
        public int frames;
        public double ms;

        public Dictionary<string, object> ToData() =>
            new Dictionary<string, object> { ["path"] = path, ["picture"] = picture, ["frames"] = frames, ["ms"] = Math.Round(ms) };
    }

    /// <summary>
    /// 이미지 잔상 세기: 게임이 ImageLoads로 알린 불러오기마다, 새 그림이 오기 전에 이전 그림이 보인 프레임을 센다.
    /// 어댑터는 이것을 이어 그 UI 시스템의 그림을 그리는 것이 무엇을 보여 주는지, 보이는지, 경로가 무엇인지만 답한다.
    /// </summary>
    public abstract class GhostCounter
    {
        sealed class Load
        {
            public object image;
            /// <summary>불러오기를 시작할 때 보여 주던 그림.</summary>
            public Object previous;
            public string path, picture;
            public int frames;
            public double ms;
            public bool finished;
        }

        readonly List<Load> m_Loads = new List<Load>();
        double m_LastTick;
        bool m_Hooked;

        /// <summary>게임이 넘긴 것(Component, VisualElement 등)에서 이 UI 시스템의 그림을 그리는 것. 이 UI 시스템의 것이 아니면 null.</summary>
        protected abstract object ImageOf(object given);

        /// <summary>지금 보여 주는 그림. 없으면 null.</summary>
        protected abstract Object PictureOf(object image);

        /// <summary>화면에 그려지고 있는지. 꺼졌거나 투명하면 이전 그림이 남아 있어도 보이지 않는다.</summary>
        protected abstract bool Showing(object image);

        /// <summary>불러오는 중에 없어졌는지(닫힌 팝업 등).</summary>
        protected abstract bool Gone(object image);

        /// <summary>layout과 같은 경로.</summary>
        protected abstract string PathOf(object image);

        /// <summary>게임의 알림을 받기 시작한다. 여러 번 불러도 한 번만 건다.</summary>
        public void Hook()
        {
            if (!m_Hooked)
            {
                m_Hooked = true;
                ImageLoads.OnStarted += Started;
                ImageLoads.OnFinished += Finished;
            }
            m_LastTick = Time.realtimeSinceStartupAsDouble;
        }

        void Started(object given)
        {
            object image = ImageOf(given);
            if (image == null) return;
            // 같은 이미지의 앞 불러오기가 끝나기 전에 다시 시작했으면, 앞의 것은 거기서 끝난 것으로 친다
            End(image);
            Object previous = PictureOf(image);
            // 보여 주던 그림이 없으면 잔상이 될 것도 없다
            if (previous == null) return;
            m_Loads.Add(new Load { image = image, previous = previous, path = PathOf(image), picture = previous.name });
        }

        void Finished(object given)
        {
            object image = ImageOf(given);
            if (image != null) End(image);
        }

        void End(object image)
        {
            foreach (Load load in m_Loads)
                if (ReferenceEquals(load.image, image)) load.finished = true;
            // 잔상이 없었던 불러오기는 남길 것이 없다
            m_Loads.RemoveAll(load => load.finished && load.frames == 0);
        }

        /// <summary>프레임마다 한 번 부른다. 불러오는 중인 이미지가 아직 이전 그림을 보여 주고 있으면 그 프레임을 센다.</summary>
        public void Tick()
        {
            double now = Time.realtimeSinceStartupAsDouble, ms = (now - m_LastTick) * 1000.0;
            m_LastTick = now;
            foreach (Load load in m_Loads)
            {
                if (load.finished) continue;
                if (Gone(load.image)) load.finished = true;
                else if (Showing(load.image) && PictureOf(load.image) == load.previous)
                {
                    load.frames++;
                    load.ms += ms;
                }
            }
            m_Loads.RemoveAll(load => load.finished && load.frames == 0);
        }

        /// <summary>
        /// 앞의 호출부터 지금까지 잔상이 보인 이미지들을 돌려주고 새로 세기 시작한다.
        /// 아직 불러오는 중인 것은 지금까지 센 만큼만 들어가고, 그 뒤는 다음 호출에 나온다.
        /// </summary>
        public List<GhostImage> Take()
        {
            var images = new List<GhostImage>();
            foreach (Load load in m_Loads)
            {
                if (load.frames == 0) continue;
                images.Add(new GhostImage { path = load.path, picture = load.picture, frames = load.frames, ms = load.ms });
                load.frames = 0;
                load.ms = 0;
            }
            m_Loads.RemoveAll(load => load.finished);
            return images;
        }
    }
}
