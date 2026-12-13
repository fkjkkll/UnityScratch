namespace GameLogic.Launch
{
    /// <summary>启动流程的阶段，用于界面文案与日志。</summary>
    public enum BootPhase
    {
        InitializingAssets = 0,
        LoadingConfig = 1,
        CreatingModules = 2,
        LoadingScene = 3,
    }
}
