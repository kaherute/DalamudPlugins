namespace EurekaHero;

// Keep explanatory text independent of the character, their party, and the journal.
internal static class AboutGuide
{
    internal readonly record struct Part(string Heading,string Body);
    internal readonly record struct Chapter(string Title,Part[] Parts);

    internal const string AsideTitle="作者的碎碎念，大可不看";
    internal const string AsideText=
        "如果日本是黑客的新手村，那么ff14一定是kj作者的新手村。\n"+
        "就像吉田做的游戏是给脚本玩的一样，\n"+
        "大学的课题、毕业论文都是给AI做的。\n"+
        "叔叔说得没错，大学就应该提前找个女朋友享受人生啊.jpg";

    // At 16 stacks the cap is floor(base HP * 26 / 10), one stack higher than the last gain.
    internal const int RenewReliable=(684*16*10+9)/26;
    internal const int RenewPossible=(756*16*10+9)/26;
    internal static readonly Chapter[] Chapters=[
        new("缘起",[
            new("","2025年在日考学，状态很是低迷，开了个日服号沉迷ff14。"),
            new("","在日服跟了好多趟BA车，这套叠豪杰的手法就是从某位车头那儿学来的，在此致谢。"),
            new("","人家并不认识我，也没指导过我。我是看着人家操作，有样学样，自己摸索出来的。为了不让这个插件给人家添麻烦，这里就不写对方的角色名、所在服务器，也不写发车用的语音服务器和频道了。"),
            new("","第一次做插件，若使用体验不佳，还请多多包容。")
        ]),
        new("实现原理",[
            new("同一跳伤害，换一套装备就能叠层",
                "有「豪杰的记忆」时，插件按单次伤害达到当时最大 HP 的一半来判断能否加层。比如第 5 跳最低伤害为 1,710。穿 17,843 HP 的高装远远不够，换成 3,010 HP 的低装，只需 1,505 伤害就够了。"),
            new("低装吃伤害，高装吃回血",
                "插件调用你保存的两套装备，在双刃剑扣血前切低装，扣血后立刻换回高装。换回高装只会抬高上限。脱战时一次自然回血约为最大 HP 的 10%，所以要穿高装等回血。"),
            new("两种节拍分开计时",
                "插件通过高装下的 HP 变化校准自然回血，再用双刃剑的状态参数、实际掉血和豪杰层数校准自伤。两者的间隔都约为 3 秒，发生的时刻可以不同。"),
            new("每一跳都重新算",
                "待机时按 70 级、品级 300 同步估算 HP。开始后先取消超越之力，再核对两套装备的 HP。第 n 跳按 342 × n 到 378 × n 估算。插件逐跳检查能否达到半血、能否活下来，也会把伤害偏低没加层的情况算进轮数。"),
            new("为什么通常要开两次双刃剑",
                "每层豪杰增加零层最大 HP 的 10%，半血门槛也跟着变高。第一轮能加几层取决于回血和伤害。下一轮保留已有层数，从高装满血重新开始。每次点击只跑一轮。"),
            new("叠满与续层",
                "叠到 16 层，或满层时确认剩余时间刷新到约 15 分钟，就立即尝试取消双刃剑。等效果消失并回到高装后，缺少超越之力时可点「快速返回标题画面」，自行重登取回。")
        ]),
        new("配装阈值",[
            new("先看零层 HP",
                "以下数值都按副本同步后、零层豪杰、无超越之力计算，已计入小队和食物。高装用日常套装，低装可只穿推荐武器和职业水晶。两套须为同一职业，低装 HP 不能高于高装。"),
            new("两轮推荐区间",
                $"高装至少 {RoundBound.RecommendedHigh:N0} HP，低装 {RoundBound.RecommendedLow:N0}～{RoundBound.RecommendedTop:N0} HP。高装越高越利于回血。低装在区间外也可能两轮完成，以面板复核为准。"),
            new("小队加成与食物",
                "四个坦克只穿「装备套装」页推荐的武器和职业水晶，在小队加成 5%、无食物时，低装都落在两轮推荐区间内。绝枪也无需额外吃食物。再加耐力可能需要第三轮。"),
            new("从 15 层叠到 16 层",
                $"低装在 {RoundBound.ReliableTop:N0} HP 以内，第 16 跳最低伤害也够过半血门槛。{RoundBound.ReliableTop+1:N0}～{RoundBound.PossibleTop:N0} HP 要看伤害浮动，可能整轮不涨层。{RoundBound.PossibleTop+1:N0} HP 起，最高伤害也不够。"),
            new("为什么只差 1 HP 就不行",
                "第 16 跳为 5,472～6,048 伤害。零层 4,838 HP 到 15 层时是 12,095 HP，需要 6,048 伤害。零层 4,839 HP 则是 12,097 HP，需要 6,049 伤害，刚好差 1 点。"),
            new("满层续时的上限更低",
                $"续层时已经有 16 层，最大 HP 按零层的 2.6 倍向下取整。零层 {RenewReliable:N0} HP 以内，最低伤害也够。{RenewReliable+1:N0}～{RenewPossible:N0} HP 要看浮动。{RenewPossible+1:N0} HP 起无法续层。"),
            new("低装也不能太低",
                $"零层想接第 5 跳，低装上限至少要有 {Engine.UpperFor(5,true)+Engine.Margin+3:N0} HP。能接这一跳不代表后面也能接。插件会逐层核对，无法安全推进时说明卡在哪一层。"),
            new("轮数如何估算",RoundBound.Assumptions)
        ]),
        new("换装急救",[
            new("第 4 跳后用药，第 5 跳起选装",
                "先穿高装承受前几跳，第 4 跳后尝试用优雷卡恢复药。确认持续恢复生效后才切低装。第 6 跳后还没确认药效，就停止追层。预计切回低装不能满血时，才考虑瞬回药或职业治疗。"),
            new("什么时候切低装",
                "下一跳最高伤害至少要达到低装最大 HP 的一半。满足条件后，插件从下一跳前 1.16 秒开始尝试切低装。只剩 0.50 秒或更短时，就不再切入。"),
            new($"为什么会提前收手 · {Engine.Margin} HP",
                $"取当前 HP 和「低装最大 HP 减 2」中较小的一个，再减去下一跳最高伤害。余量必须大于 {Engine.Margin} HP 才会切入低装。预留的 2 HP 用于处理取整误差。"),
            new("预警出现时",
                $"一般在下一跳前 {Engine.CheckAt:F2} 秒内检查致死风险。节拍不确定时提前检查。例如第 15 跳最高 {Engine.UpperFor(15,true):N0}，此时只有 5,249 HP，插件就会尝试取消文理双刃剑，不把尚未到账的回血算进去。"),
            new("取消失败后",
                "遇到致死预警且取消失败，暗骑即使开出无敌也会尝试退本。骑士、战士和绝枪必须确认无敌已生效，且到下一跳时仍能剩下超过 0.30 秒，才会留本。覆盖不足会尝试紧急退本。"),
            new("仍有掉经验的风险",
                "换装延迟、额外伤害或游戏拒绝操作都可能导致死亡。/hjm stop 会停止追层并保留急救，/hjm off 会解除全部控制，残余自伤需要自己处理。")
        ])
    ];
}
