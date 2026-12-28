/// <summary>首章与训练场共用战斗，保留各自的返回入口。</summary>
public static class ReliefSession
{
    public static bool Active { get; private set; }
    public static bool Story { get; private set; }
    public static void Start(bool story = false) { Active = true; Story = story; }
    public static void Clear() { Active = Story = false; }
}
