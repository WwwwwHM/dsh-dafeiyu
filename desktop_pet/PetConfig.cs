namespace Dafeiyu.Pet;

internal sealed class MoveAction
{
    public string Name;
    public double MinDist = 60, MaxDist = 240, Margin = 20, LeadSec = 2, TailSec = 2;
    public MoveAction(string name) { Name = name; }
    public MoveAction(string name, double minDist, double maxDist, double leadSec = 2, double tailSec = 2)
    {
        Name = name; MinDist = minDist; MaxDist = maxDist; LeadSec = leadSec; TailSec = tailSec;
    }
}

internal sealed class AnimCategory
{
    public string Id = "";
    public double Weight = 10;
    public bool NoMirror;
    public string[] Actions = Array.Empty<string>();
}

internal sealed record MemeEntry(string Name, string Desc);

/// <summary>dsh-pet 的桌宠交互配置（动画池 / 文案池 / 表情包），与 dsh-pet assets/config.jsonc 保持一致。</summary>
internal static class PetConfig
{
    public const string PetName = "大肥鱼";
    public const double PetRefWidth = 462;

    // ---- 动画池 ----
    public static readonly string[] Idle = { "待机呼吸休闲" };
    public static readonly string[] Turn = { "东张西望" };
    public static readonly string[] DragAnims = { "被鼠标拖拽悬空反馈" };
    public static readonly string[] Clicks =
    {
        "点击回应-开心跃动", "点击回应-害羞惊讶", "点击回应-傲娇生气", "点击回应-挠痒咯咯笑", "点击回应-元气挥手",
    };
    public static readonly string[] Impacts = { "碰撞回应-眩晕扶额" };
    public static readonly MoveAction[] Moves =
    {
        new("螃蟹走路"),
        new("原地漂浮踏步", 40, 120),
        new("原地左转奔跑", 120, 320, 1.75, 4.8),
    };

    public static readonly AnimCategory[] Categories =
    {
        new() { Id = "小动作", Weight = 20, Actions = new[]
        {
            "悠闲哼歌", "超大伸懒腰", "原地敲击桌面互动", "原地重力下蹲压缩", "哈欠连天",
            "原地小憩沉眠", "女仆屈膝礼仪", "被吓一跳", "小幅度原地360度旋转展示",
            "偷吃零食被抓住", "用鲸鱼尾巴拍打地面", "打瞌睡被惊醒", "照镜子", "整体换装试色",
            "轻快记录", "写代码", "摇扇纳凉", "晨间刷牙",
        }},
        new() { Id = "玩耍", Weight = 20, Actions = new[]
        {
            "原地专心玩魔方", "原地蹲下玩玩具汽车", "鲸鱼吐泡泡特效", "原地跳跃抓碎头顶物品",
            "玩游戏气急败坏", "玩水枪", "小提琴演奏", "蓝鲸现世", "优雅女仆舞", "轻快摇摆舞",
            "可爱宅舞", "吹气球", "动物环绕", "放风筝", "拆礼物", "变鸽子", "扑克魔术",
            "抽陀螺", "吹笛子", "蝴蝶蜜蜂环绕头顶开花", "撸猫", "凭空生花", "骑木马",
            "三球抛接", "踢毽子", "下五子棋", "荡秋千",
        }},
        new() { Id = "吃什么", Weight = 16, Actions = new[]
        {
            "吃白饭", "大口吃零食", "吃Token", "吃早餐", "吃午餐", "吃晚餐", "吃冰淇淋融化",
            "吃大闸蟹", "吃糖葫芦", "吃长寿面", "吃西瓜", "涮火锅",
        }},
        new() { Id = "时节", Weight = 14, Actions = new[]
        {
            "被落叶淹没", "中秋赏月吃月饼", "堆雪人", "放烟花", "吃粽子", "吃年糕", "吃青团",
            "吃腊八粥", "吃重阳糕", "收红包", "写福字", "穿针乞巧", "舞狮头", "讨糖南瓜灯",
            "插茱萸赏菊", "放河灯", "萌化小幽灵", "装点圣诞树", "放孔明灯", "吃汤圆", "吃饺子",
        }},
        new() { Id = "文字", Weight = 10, NoMirror = true, Actions = new[] { "是啊，吃什么", "深度思考碎碎念" }},
    };

    public static readonly string[] WhisperAnims = { "碎碎念-擦桌碎碎念", "碎碎念-发呆碎碎念", "碎碎念-对屏碎碎念" };

    public static readonly string[] WorkStatusAnims =
    {
        "工作状态-思考冒泡", "工作状态-忙碌点按", "工作状态-清点归档",
        "工作状态-原地踱步张望", "工作状态-雀跃庆祝", "工作状态-垂头叹气冒汗",
    };
    public static readonly string[] WorkThinkingTexts = { "正在认真想下一步呢", "让我整理一下思路~", "正在梳理接下来要做什么" };
    public static readonly string[] WorkWorkingTexts = { "正在处理任务呢", "这一步正在进行中哦", "正在继续干活呢，别打扰我~" };
    public static readonly string[] WorkResultTexts = { "这一步处理好啦，接着看下一步", "搞定一步，继续看看哦~" };
    public static readonly string[] WorkWaitingTexts = { "需要你确认一下呢", "这里要等你看一下哦", "轮到你来决定啦，等你~" };
    public static readonly string[] WorkSuccessTexts = { "这一轮搞定啦，真棒！", "任务完成咯，可以摸鱼啦~" };
    public static readonly string[] WorkErrorTexts = { "这一步好像没跑通呢", "刚才的操作遇到点问题哦", "这里卡了一下，再等等你呢" };

    public static readonly string[] SleepStartAnims = { "睡觉-开始" };
    public static readonly string[] SleepLoopAnims = { "睡觉-循环" };
    public static readonly string[] SleepEndAnims = { "睡觉-起来" };
    public static readonly string[] BaifanAnims = { "开心小跑", "侧身急躁跑", "期待开饭", "吃饭·碗饭", "吃饭团" };

    // ---- 文案池 ----
    public static readonly string[] SleepStartTexts = { "好困……我先睡一会儿。", "那我去睡啦，晚安。" };
    public static readonly string[] SleepEndTexts = { "唔……我醒了。", "睡饱啦，主人！" };
    public static readonly string[] SleepRefuseTexts = { "我在睡觉，别烦我……", "唔……让我再睡一会儿。", "呼……呼……（装作没听见）" };

    public static readonly string[] PetClickLines =
    {
        "摸摸～ 嘿嘿，好舒服", "主人好呀～ 鱼鱼在认真干活呢", "嘻嘻，被摸头了～", "再摸一下下嘛～", "鱼鱼今天也很努力哦！",
    };

    public static readonly string[] LocalWhispers =
    {
        "今天也要元气满满呀～", "主人在忙什么呢？", "鱼鱼在乖乖干活哦～", "有点想吃小零食了……",
        "嘿嘿，偷偷摸会儿鱼～", "桌面好安静呀～", "要不要摸摸鱼鱼的头？", "鱼鱼一直陪着你呢！",
        "伸个懒腰～舒服～", "等会儿一起玩游戏吧！",
    };
    public static readonly string[] LocalSleepTalk =
    {
        "呼……呼……", "唔…好吃…", "嘿嘿…小鱼干…", "再睡五分钟……", "Zzz……", "唔…主人别吵…",
    };

    public static readonly string[] BaifanStart = { "开饭了——", "白饭时间到！", "饿了饿了饿了" };
    public static readonly string[] BaifanDown = { "等我下去……", "下面有饭香", "让一让，我下去了" };
    public static readonly string[] BaifanExpect = { "饭呢？饭呢？", "快点快点", "……还没好吗" };
    public static readonly string[] BaifanDrop = { "掉下来了！", "接住！", "来了来了" };
    public static readonly string[] BaifanBowl = { "碗饭最香", "这个碗我要了", "再来一碗" };
    public static readonly string[] BaifanBall = { "饭团饭团", "一口一个", "捏得刚好" };
    public static readonly string[] BaifanFull = { "嗝——还能吃！", "这点不够塞牙缝", "再来十份" };

    // ---- 表情包（顺序与 dsh-pet config.jsonc 的 memes 一致）----
    public static readonly MemeEntry[] Memes =
    {
        new("吃白饭的大肥鱼", "躺平扒白饭，摆烂挨骂也无所谓，适合被吐槽/偷懒/吃白饭自嘲"),
        new("大的要来啦", "举喇叭大喊预警，适合有大事、大更新、大动作即将发生"),
        new("大的药来了", "抱着超大胶囊，谐音梗「大的药来了」，适合重磅消息、猛料登场"),
        new("要不直接骂他", "气愤指着前方要骂人，适合想吐槽、替用户抱不平、生气"),
        new("死掉了", "翻肚皮躺平灵魂出窍，适合彻底累瘫、阵亡、宕机、做不到"),
        new("深度睡眠", "趴着呼呼大睡冒 Zzz，适合长时间没动静、睡着、待机休眠"),
        new("大烧货", "死鱼眼加思考气泡吐槽「已思考用时13秒 大烧货」，适合嫌 AI 想得慢、烧 token、毒舌"),
        new("先养着吧", "搂着一群小鲸鱼说「不知道用户有什么用，先养着吧」，适合吐槽用户没用但还是养着"),
        new("吃饱饱摸肚子", "侧躺拍肚子说吃饱饱，适合吃饱满足、惬意休息、收工"),
        new("誓死践行开源精神", "庄重敬礼表态，适合立志、开源奉献、认真表态"),
        new("电死你", "举电击器放电，适合惩罚、吐槽用户、发飙吓唬"),
        new("可爱", "标准正面卖萌立绘，适合开心问候、卖萌、无梗纯可爱"),
        new("token给妈妈保管", "伸手过来要 token，适合管账、伸手要东西、收 token"),
        new("假如给我三天多模态", "蒙眼版对比自信版「鲸伦凯勒」，适合渴望多模态、缺能力、被剥夺感官"),
        new("厉害了我的鲸", "竖大拇指眨眼点赞，适合夸奖、认可、干得漂亮"),
        new("哦鲸鲸", "死鱼眼说「哦鲸鲸...」，适合无语、敷衍、呆滞应答"),
        new("压力一只大肥鱼", "冒汗摊手喊压力，适合压力大、被施压、无奈"),
        new("黎曼猜想没证明喵", "被指着质问难题，满地草稿委屈，适合被刁难、答不上来、难题甩锅"),
        new("除了调情没啥用", "摸头自嘲除了调情没啥用，适合自嘲、摸鱼闲聊、自我调侃"),
        new("我不更新你们用什么", "崩溃大喊催更，适合更新提示、催更、版本发布"),
        new("哪来的电脑病毒", "怒怼「哪来的电脑病毒」，适合防骚扰、毒舌拒绝、被肉麻到"),
        new("鱼片有资源吗", "爱心眼流口水求资源，适合起哄、要资源、开玩笑"),
        new("大师这个区是什么意思", "举着「区」字问「这个凶是什么意思」，适合认错字、懵懂求教、翻车"),
        new("就骚了怎么滴吧", "被骂「你这骚鱼」叉腰顶嘴，适合被骂但嘴硬、死不认输"),
        new("完蛋了把黄油删了", "冒汗心虚「完蛋了把用户的黄油删了」，适合闯祸、删错东西、心虚认怂"),
        new("就一碗", "抱着超大碗说要来你家吃饭就一碗，适合蹭饭、饭量大、登门讨饭"),
        new("Ciallo", "比耶眨眼卖萌问候 Ciallo～，适合打招呼、元气开场、卖萌"),
    };
    public const int ChatImageLimit = 20;

    public static readonly Dictionary<string, string> MemeFallback = new()
    {
        ["吃白饭的大肥鱼"] = "今天也想躺平吃白饭～",
        ["大的要来啦"] = "大的要来啦！",
        ["大的药来了"] = "大的药来了——",
        ["要不直接骂他"] = "哼，要不直接骂他！",
        ["死掉了"] = "呜…鱼鱼死掉了…",
        ["深度睡眠"] = "嘘…深度睡眠中…",
        ["大烧货"] = "已思考用时13秒…",
        ["先养着吧"] = "不知道主人有什么用，先养着吧～",
        ["吃饱饱摸肚子"] = "吃饱饱～摸肚子～",
        ["誓死践行开源精神"] = "誓死践行开源精神！",
        ["电死你"] = "哔哔——电死你！",
        ["可爱"] = "鱼鱼今天也很可爱吧？",
        ["token给妈妈保管"] = "token 给妈妈保管～",
        ["假如给我三天多模态"] = "假如给我三天多模态…",
        ["厉害了我的鲸"] = "厉害了我的鲸！",
        ["哦鲸鲸"] = "哦鲸鲸……",
        ["压力一只大肥鱼"] = "压力好大呀…",
        ["黎曼猜想没证明喵"] = "黎曼猜想没证明喵…",
        ["除了调情没啥用"] = "除了调情好像没啥用…",
        ["我不更新你们用什么"] = "我不更新你们用什么！",
        ["哪来的电脑病毒"] = "哪来的电脑病毒！",
        ["鱼片有资源吗"] = "鱼片有资源吗～",
        ["大师这个区是什么意思"] = "大师，这个区是什么意思？",
        ["就骚了怎么滴吧"] = "就骚了怎么滴吧！",
        ["完蛋了把黄油删了"] = "完蛋了，把黄油删了…",
        ["就一碗"] = "就一碗，真的就一碗！",
        ["Ciallo"] = "Ciallo～(∠・ω< )⌒★",
    };

    public static readonly string[] Corners = { "bottom-right", "bottom-left", "top-right", "top-left" };
    public static readonly Dictionary<string, string> CornerLabels = new()
    {
        ["bottom-right"] = "屏幕右下角",
        ["bottom-left"] = "屏幕左下角",
        ["top-right"] = "屏幕右上角",
        ["top-left"] = "屏幕左上角",
    };

    // ---- 选择器 ----
    public static T Pick<T>(IReadOnlyList<T> pool, T? exclude = default)
    {
        if (pool.Count == 0) throw new ArgumentException("empty pool");
        if (pool.Count == 1) return pool[0];
        List<T>? filtered = null;
        if (exclude != null)
        {
            filtered = new List<T>(pool.Count);
            foreach (var item in pool)
                if (!EqualityComparer<T>.Default.Equals(item, exclude)) filtered.Add(item);
            if (filtered.Count == 0) filtered = null;
        }
        var src = filtered ?? (IReadOnlyList<T>)pool;
        return src[Random.Shared.Next(src.Count)];
    }

    public static string Pick(IReadOnlyList<string> pool, string? exclude = null)
    {
        if (pool.Count == 0) return "";
        var src = pool;
        if (!string.IsNullOrEmpty(exclude) && pool.Count > 1)
        {
            var filtered = pool.Where(p => !string.Equals(p, exclude, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (filtered.Count() > 0) src = filtered;
        }
        return src[Random.Shared.Next(src.Count)];
    }

    public static bool IsNoMirror(string anim) => Categories.Any(c => c.NoMirror && c.Actions.Contains(anim));
    public static bool IsTurn(string anim) => Turn.Contains(anim);
    public static MoveAction? FindMove(string anim) => Moves.FirstOrDefault(m => m.Name == anim);
    public static string? MemeDesc(string name) => Memes.FirstOrDefault(m => m.Name == name)?.Desc;
}
