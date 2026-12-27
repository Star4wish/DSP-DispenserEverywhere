using System.Collections.Generic;
using System.Diagnostics;

namespace DispenserEverywhere.Core
{
    internal static class Log
    {
        private const int DefaultDebugThrottleMs = 2000;
        private static readonly object ThrottleLock = new object();
        private static readonly Dictionary<string, long> DebugThrottleTicks = new Dictionary<string, long>();

        internal static void Init()
        {
            Info("[DispenserEverywhere] 日志已就绪");
        }

        internal static bool IsVerbose
        {
            get { return ModConfig.Verbose != null && ModConfig.Verbose.Value; }
        }

        /// <summary>
        /// 高频（每帧）调试日志的限流闸门：同一 key 每 intervalMs 最多放行一次。
        /// 先判断再拼字符串，避免关闭 Verbose 或限流期间产生无谓分配。
        /// </summary>
        internal static bool DebugThrottledDue(string key, int intervalMs = DefaultDebugThrottleMs)
        {
            if (!IsVerbose) return false;
            long now = Stopwatch.GetTimestamp();
            long intervalTicks = Stopwatch.Frequency * intervalMs / 1000L;
            lock (ThrottleLock)
            {
                long last;
                if (DebugThrottleTicks.TryGetValue(key, out last) && now - last < intervalTicks) return false;
                DebugThrottleTicks[key] = now;
                return true;
            }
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
            if (IsVerbose)
            {
                Plugin.LogSource?.LogInfo("[DBG] " + msg);
            }
        }
    }
}
