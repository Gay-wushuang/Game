/// <summary>剧情入口与战斗场景共享当前章节的启动状态。</summary>
public static class ReliefSession
{
    public static bool Active { get; private set; }
    public static void Start() => Active = true;
    public static void Clear() => Active = false;
}
