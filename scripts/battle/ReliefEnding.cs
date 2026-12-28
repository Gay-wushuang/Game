/// <summary>按最后一次死亡响应结束后的生还名单结算。未出战的椿偶不记为阵亡。</summary>
public sealed record ReliefEnding(string Title,string Story)
{
    public static ReliefEnding Resolve(BattleOutcome outcome, int act, bool iron, bool moon, bool courier,
        bool joined, bool fan, bool ledger, bool crossed, bool pursuerDown, bool rescued, bool orderDelivered = false)
    {
        if (!iron && !moon && !courier && !fan)
            return act switch
            {
                1 => new("覆灭 · 北门无应答","天亮了。换防的人在门外敲了两下，门里始终没人敲回来。"),
                2 => new("覆灭 · 墨迹未干","书记把最后一页也涂黑了。天亮以后，谁都说不清昨夜有多少人守在这里。"),
                _ => new("覆灭 · 钟下长眠","钟绳缠在最后一个人的手腕上。城里的人等了一夜，没听见钟响。")
            };
        if (outcome != BattleOutcome.PlayerVictory)
            return act switch
            {
                1 => new("失守 · 换防迟了","等到接班的人赶来，北门已经落锁。幸存的人守到了天亮，却没能轮休。"),
                2 => new("失守 · 书库封闭","油灯烧尽了。门上的封条重新合拢，伤员和那本名册一起留在了里面。"),
                _ => new("失守 · 误了晨钟","最后的钟点过去了。城门依令封闭，塔上的人还活着，城下的队伍却散了。")
            };
        if (!iron && !moon)
            return courier ? new("惨胜 · 第一次点名","传令兵照着值班簿喊出两位守将的名字。等了很久，他替她们各答了一声到。")
                : new("惨胜 · 最后一根线","椿偶用最后一根线拉响了钟。她把三个人的名签一一绑回了绳上。");
        if (!courier && !moon && fan)
            return new("惨胜 · 半面盾", orderDelivered
                ? "荆铁把月杖和送到的军令靠在盾后。椿偶问：「还缺人换班吗？」荆铁让了半步。"
                : "荆铁把月杖靠在盾后，又给传令兵留了个位置。椿偶问：「还缺人换班吗？」荆铁让了半步。");
        if (!courier && !moon)
            return new("惨胜 · 独守", orderDelivered
                ? "荆铁举起盾。夹在月杖旁的军令已经盖上签收印，这一班又只剩她值了。"
                : "荆铁把月杖靠在盾后，在盾沿敲了两下。没人应声，这一班又只剩她值了。");
        if (!courier && !iron)
            return new("惨胜 · 盾的重量","神无月背起荆铁的盾。她终于知道，那句「站到我后面」有多重。");
        if (!iron)
            return new("惨胜 · 空着的盾位","神无月接过岗哨，传令兵敲了两下盾。以前荆铁会在另一面敲回来。");
        if (!moon)
            return new("惨胜 · 月下缺席","传令兵递来交接簿。荆铁写下自己的名字，给神无月留了一行。");
        if (!courier)
            return new("惨胜 · 无人签收", orderDelivered
                ? "两位守将签收了军令。神无月问送信人那一栏该填谁，荆铁报出了他的名字。"
                : "两位守将一起拉响晨钟。值班簿的最后一页留给了传令兵，军令始终没有送到。");
        if (joined && !fan)
            return new("惨胜 · 断线","三人按时抵达。荆铁收盾时，才发现拴住门闩的红线另一头再也没有动过。");
        if (ledger && crossed && pursuerDown)
            return new("大获全胜 · 全员到齐","追兵止步，名册上的人一个个答到。最后传令兵喊了荆铁的名字。她终于肯把盾放下。");
        if (rescued)
            return new("胜利 · 再答一声到","点名时，有人把已经划掉的名字念了出来。从钟楼那头传来一声有点发颤的「到」。");
        if (!ledger)
            return new("胜利 · 先送活人","近路上留下两道担架的辙印。名册没能带出来，伤员们围着灯，亲手把名字写了回去。");
        return pursuerDown ? new("胜利 · 天光入册","追兵被挡在塔下。神无月念完名册，荆铁把最后一班岗交给了送信的少年。")
            : new("险胜 · 追兵在阶下","晨钟刚响，楼梯上就传来铁靴声。名册已经送走，荆铁重新举起了盾。");
    }
}
