using System;
using System.Threading;

namespace ApixPress.App.Helpers;

/// <summary>
/// 空闲内存归还：把已死亡的对象从提交内存（committed）里挤出去还给 OS。
/// GC 默认保留已提交页复用，界面冷路径（弹窗、代码生成、大响应）产生的 gen2 死亡对象
/// 会长期虚占 committed；工作区闲置一段时间或窗口最小化后做一次完整压缩回收即可归还。
/// 只在 UI 空闲或最小化时触发，活跃操作期间不会引入停顿。
/// </summary>
public static class MemoryPressureRelief
{
    private const int IdleMilliseconds = 30_000;
    private static readonly Timer IdleTimer = new(_ => RequestRelief(), null, IdleMilliseconds, Timeout.Infinite);
    private static int _pending;
    private static long _lastReliefTicks;

    /// <summary>任何用户活动调用：重置空闲计时，且刚归还过就不重复打扰。</summary>
    public static void NotifyActivity()
    {
        IdleTimer.Change(IdleMilliseconds, Timeout.Infinite);
    }

    /// <summary>最小化等确定性可归还时机：跳过空闲等待立即压缩回收（10 秒去抖）。</summary>
    public static void RequestReliefNow()
    {
        if (Interlocked.Exchange(ref _pending, 1) != 0)
        {
            return;
        }

        // Timer 回调在线程池线程执行 GC.Collect，不阻塞 UI；压缩碎片但保留并发段
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                var last = Interlocked.Read(ref _lastReliefTicks);
                if (Environment.TickCount64 - last < 10_000)
                {
                    return;
                }

                Interlocked.Exchange(ref _lastReliefTicks, Environment.TickCount64);
                // Aggressive 模式（真正归还提交页）要求 blocking:true，运行时会挂起托管线程；
                // 只在空闲/最小化时触发，此时代价不可见
                GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            }
            finally
            {
                Interlocked.Exchange(ref _pending, 0);
            }
        });
    }

    private static void RequestRelief()
    {
        IdleTimer.Change(Timeout.Infinite, Timeout.Infinite);
        RequestReliefNow();
    }
}
