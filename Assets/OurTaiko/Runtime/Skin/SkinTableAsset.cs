using UnityEngine;

namespace OurTaiko
{
    /// <summary>
    /// The table of a prefab or art set under Resources, made for a player build beside it as
    /// Resources/SkinTables/&lt;its path> (Editor.SkinTableBuild) and read by Skin.Load.
    /// </summary>
    public sealed class SkinTableAsset : ScriptableObject
    {
        public const string Folder = "SkinTables/";
        public SkinTable table = new SkinTable();
    }
}
