using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OurTaiko
{
    /// <summary>
    /// The touch button that turns the Oni column between おに and おに(裏) (issue #179). It wears the
    /// colour of the course it leads to and names it; the drum's ten right presses on the column do the same.
    /// </summary>
    public sealed class UraSwitchButton
    {
        static readonly Color Ink = new Color32(0x1e, 0x16, 0x1a, 0xff);
        static readonly Color Shadow = new Color32(0x00, 0x00, 0x00, 0x59);
        static readonly Color OniColor = new Color32(0xe4, 0x2c, 0x8f, 0xff);
        static readonly Color UraColor = new Color32(0x6c, 0x4a, 0xdc, 0xff);

        public RectTransform Root { get; }
        public PointerRelay Relay { get; }
        public bool Visible => Root.gameObject.activeSelf;
        /// <summary>The course a tap leads to: Ura while the column shows おに.</summary>
        public Difficulty Target { get; private set; }

        readonly CanvasGroup group;
        readonly Image fill;
        readonly TextMeshProUGUI label;
        bool filled;

        /// <summary>
        /// The button under `parent`, hidden until Show. width and height are in the parent's pixels;
        /// the corners are fully round.
        /// </summary>
        public UraSwitchButton(Transform parent, float width, float height, Action tapped)
        {
            Root = SkinUi.Rect("Ura Switch", parent, width, height);
            group = Root.gameObject.AddComponent<CanvasGroup>();
            var hit = Root.gameObject.AddComponent<Image>();
            hit.color = Color.clear;
            hit.raycastTarget = true;
            float radius = height / 2, rim = Mathf.Max(3, Mathf.Round(height * 0.08f));
            Box("Shadow", Shadow, width, height, radius, rim);
            Box("Rim", Ink, width, height, radius, 0);
            fill = Box("Fill", OniColor, width - rim * 2, height - rim * 2, radius - rim, 0);
            label = SkinUi.Text("Label", Root, Mathf.Round(height * 0.46f));
            label.rectTransform.Center(width / 2, height / 2);
            Relay = Root.gameObject.AddComponent<PointerRelay>();
            Relay.Clicked = tapped;
            Root.gameObject.SetActive(false);
        }

        Image Box(string name, Color color, float width, float height, float radius, float drop)
        {
            var image = SettingsShapes.Box(name, Root, color, radius);
            image.rectTransform.sizeDelta = new Vector2(width, height);
            image.rectTransform.Center(Root.sizeDelta.x / 2, Root.sizeDelta.y / 2 + drop);
            return image;
        }

        /// <summary>Shows the button for a column now showing Ura (or Oni), faded with the panel it sits on.</summary>
        public void Show(bool visible, bool showsUra, float alpha = 1)
        {
            if (Root.gameObject.activeSelf != visible) Root.gameObject.SetActive(visible);
            if (!visible) return;
            group.alpha = alpha;
            var target = showsUra ? Difficulty.Oni : Difficulty.Ura;
            if (filled && target == Target) return;
            filled = true;
            Target = target;
            fill.color = target == Difficulty.Ura ? UraColor : OniColor;
            label.text = L10n.Get("Menu", target == Difficulty.Ura ? "select.uraSwitch.toUra" : "select.uraSwitch.toOni");
            label.Squeeze(Root.sizeDelta.x - Root.sizeDelta.y * 0.6f);
        }
    }
}
