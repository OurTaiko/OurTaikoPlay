using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>
    /// One of the hall's cabinets: near and far shapes, the drums' light when they are struck, the lamps and the
    /// board over it. What its screen shows is CabinetScreen's.
    /// </summary>
    public sealed class HallCabinet : MonoBehaviour
    {
        /// <summary>The far shape beyond this many metres, the near one again a little closer.</summary>
        const float FarFrom = 6, NearAgain = 5.5f;
        /// <summary>How long a drum shines after a strike (drum.json's glowSeconds).</summary>
        const float GlowSeconds = 0.16f;
        static readonly int Glow = Shader.PropertyToID("_Glow"), Lamp = Shader.PropertyToID("_Lamp"), Sticks = Shader.PropertyToID("_Sticks");

        /// <summary>1 to 4, from the left.</summary>
        public int id;
        public MeshFilter shape;
        public MeshRenderer body, screen, board;
        public Mesh near, far;

        Material material;
        Color lamp;
        // By part, as the shader has them: 1P's skin, 2P's, 1P's rim, 2P's.
        readonly float[] struckAt = { -1, -1, -1, -1 };
        bool glowing;

        /// <summary>
        /// One's own copy, so that the four light up apart and stay in one batch. Made when first asked for: the hall
        /// asks in its Awake, and whose comes first is not the same in the Editor and in a built game.
        /// </summary>
        Material Paint
        {
            get
            {
                if (material != null) return material;
                body.sharedMaterial = material = new Material(body.sharedMaterial);
                lamp = material.GetColor(Lamp);
                return material;
            }
        }

        void OnDestroy() => Destroy(material);

        /// <summary>A strike on a drum.</summary>
        /// <param name="seat">1 or 2.</param>
        /// <param name="isKa">On the rim.</param>
        public void Strike(int seat, bool isKa)
        {
            struckAt[seat - 1 + (isKa ? 2 : 0)] = Time.unscaledTime;
            glowing = true;
        }

        /// <summary>2P's sticks are in the bag while nobody stands there.</summary>
        public void ShowSpareSticks(bool shown) => Paint.SetFloat(Sticks, shown ? 1 : 0);

        /// <summary>Takes the shape for somebody who looks from here.</summary>
        public void SeenFrom(Vector3 eye)
        {
            float distance = Vector3.Distance(eye, transform.position + Vector3.up);
            if (shape.sharedMesh == near ? distance > FarFrom : distance < NearAgain) shape.sharedMesh = distance > NearAgain ? far : near;
        }

        void Update()
        {
            if (!glowing) return;
            var light = Vector4.zero;
            glowing = false;
            for (int i = 0; i < 4; i++)
            {
                float left = 1 - (Time.unscaledTime - struckAt[i]) / GlowSeconds;
                if (struckAt[i] < 0 || left <= 0) continue;
                light[i] = left; glowing = true;
            }
            Paint.SetVector(Glow, light);
            // The lanterns beside the screen answer in the strike's colour.
            float don = Mathf.Max(light.x, light.y), ka = Mathf.Max(light.z, light.w);
            Paint.SetColor(Lamp, lamp + new Color(0.5f, 0.1f, 0.05f) * don + new Color(0.05f, 0.25f, 0.5f) * ka);
        }
    }
}
