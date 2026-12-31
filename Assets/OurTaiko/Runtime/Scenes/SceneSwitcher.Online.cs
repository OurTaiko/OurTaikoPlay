namespace OurTaiko
{
    public sealed partial class SceneSwitcher
    {
        /// <summary>多人模式: the screen that picks one of the modes played with others online (OnlineModesScene), where leaving one of them comes back to.</summary>
        public const string OnlineModesScene = "Online.Modes";

        /// <summary>The scene was opened from the menus, or directly: not come back to from a play or a song select of its own.</summary>
        public bool FromMenus => FromScene is EntryScene or OnlineModesScene or null or "";
    }
}
