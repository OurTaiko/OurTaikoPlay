using UnityEngine.Rendering.Universal;

namespace OurTaiko.World
{
    /// <summary>
    /// Adds nothing to the hall's picture: a renderer with a feature may draw to a texture of its own first
    /// (IntermediateTextureMode.Always) and only then to the screen. Straight to the screen, the smooth edges would need
    /// the screen itself to have more samples, and on Metal each change of those keeps the former one's memory: some
    /// 30 MB for every visit to the hall.
    /// </summary>
    public sealed class HallBuffer : ScriptableRendererFeature
    {
        public override void Create() { }
        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData) { }
    }
}
