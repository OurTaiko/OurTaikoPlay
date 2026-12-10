using UnityEngine;

namespace OurTaiko.Chara
{
    /// <summary>
    /// A .glb file as it is on disk (imported by OurTaiko.Editor's GlbImporter), so the models under
    /// Resources/Chara stay glb and load the same way on every platform. Glb reads it.
    /// </summary>
    public sealed class GlbAsset : ScriptableObject
    {
        public byte[] bytes;
    }
}
