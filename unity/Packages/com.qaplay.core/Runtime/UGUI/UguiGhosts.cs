using UnityEngine;
using UnityEngine.UI;

namespace Qaplay.UGUI
{
    /// <summary>
    /// ghosting 명령의 uGUI 쪽: 그림을 그리는 것은 Graphic(Image, RawImage)이다. 세는 일은 Core의 GhostCounter가 한다.
    /// protocol/README.md의 ghosting.
    /// </summary>
    public sealed class UguiGhosts : GhostCounter
    {
        /// <summary>uGUI 어댑터가 쓰는 하나. 도메인을 다시 읽지 않고 Play를 다시 시작해도 같은 것이라 알림을 두 번 걸지 않는다.</summary>
        public static readonly UguiGhosts Shared = new UguiGhosts();

        protected override object ImageOf(object given)
        {
            if (!(given is Component image) || image == null) return null;
            Graphic graphic = image as Graphic ?? image.GetComponent<Graphic>();
            // Unity의 == 로 본다: 에디터의 GetComponent는 없을 때도 null이 아닌 빈 것을 돌려준다
            return graphic != null ? graphic : null;
        }

        protected override Object PictureOf(object image)
        {
            switch (image)
            {
                case Image picture: return picture.overrideSprite;
                case RawImage raw: return raw.texture;
                default: return null;
            }
        }

        // 화면에 그려지고 있는지. 꺼져 있거나, 투명하거나, 마스크에 잘렸으면 이전 그림이 남아 있어도 보이지 않는다
        // ponytail: 화면 밖으로 나간 이미지와 다른 요소에 가려진 이미지는 가리지 않는다. 그런 경우까지 보려면 화면 읽기(dump)의 판정을 쓴다
        protected override bool Showing(object image)
        {
            var graphic = (Graphic)image;
            return graphic.isActiveAndEnabled && graphic.canvas != null && graphic.canvas.enabled
                   && graphic.color.a > 0f && graphic.canvasRenderer.GetInheritedAlpha() > 0f && !graphic.canvasRenderer.cull;
        }

        // 없어진 이미지(닫힌 팝업 등): Unity의 == 는 지워진 오브젝트를 null로 본다
        protected override bool Gone(object image) => (Graphic)image == null;

        // layout과 같은 경로: 루트 Canvas부터의 이름을 /로 이은 것
        protected override string PathOf(object image)
        {
            Transform transform = ((Graphic)image).transform;
            Transform root = transform.GetComponentInParent<Canvas>(true)?.rootCanvas.transform;
            string path = transform.name;
            while (transform != root && transform.parent != null)
            {
                transform = transform.parent;
                path = transform.name + "/" + path;
            }
            return path;
        }
    }
}
