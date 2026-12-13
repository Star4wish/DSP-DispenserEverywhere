namespace DispenserEverywhere.Core
{
    internal static class Log
    {
        internal static void Init()
        {
            Info("[DispenserEverywhere] 日志已就绪");
        }

        internal static void Info(string msg)
        {
            Plugin.LogSource?.LogInfo(msg);
        }

        internal static void Warn(string msg)
        {
            Plugin.LogSource?.LogWarning(msg);
        }

        internal static void Error(string msg)
        {
            Plugin.LogSource?.LogError(msg);
        }

        internal static void Debug(string msg)
        {
            if (ModConfig.Verbose != null && ModConfig.Verbose.Value)
            {
                Plugin.LogSource?.LogInfo("[DBG] " + msg);
            }
        }
    }
}
