namespace InfoPanel.FPS.Etw
{
    /// <summary>
    /// ETW providers and event ids used by the standalone capture path.
    /// </summary>
    internal static class EtwProviders
    {
        public static readonly Guid DxgKrnl = new("802EC45A-1E99-4B83-9920-87C98277BA9D");
        public const int DxgKrnlPresentEventId = 0xB8;

        public static readonly Guid D3D9 = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
        public const int D3D9PresentStartEventId = 1;

        public const string SessionName = "InfoPanelFPS-ETW";
        public const string SessionNamePrefix = "InfoPanelFPS-ETW";
    }
}
