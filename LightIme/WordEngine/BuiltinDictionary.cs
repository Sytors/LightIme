namespace LightIme.WordEngine;

/// <summary>
/// Lightweight built-in high-frequency Chinese pinyin lexicon (common single characters + everyday/tech phrases).
/// Parsed into the in-memory PinyinTrie in a few milliseconds for zero-latency offline fallback.
/// </summary>
public static class BuiltinDictionary
{
    public static void Populate(PinyinTrie trie)
    {
        LoadLines(trie, SingleSyllables, baseStartWeight: 500, step: 8);
        LoadLines(trie, CommonInitials, baseStartWeight: 720, step: 12);
        LoadLines(trie, CommonPhrases, baseStartWeight: 900, step: 15);
    }

    private static void LoadLines(PinyinTrie trie, string rawData, int baseStartWeight, int step)
    {
        using var reader = new System.IO.StringReader(rawData);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            line = line.Trim();
            if (line.Length == 0 || line[0] == '#') continue;

            int colon = line.IndexOf(':');
            if (colon <= 0 || colon >= line.Length - 1) continue;

            string pinyin = line[..colon].Trim();
            string wordsPart = line[(colon + 1)..].Trim();
            string[] words = wordsPart.Split(' ', StringSplitOptions.RemoveEmptyEntries);

            int weight = baseStartWeight;
            foreach (string word in words)
            {
                trie.InsertBase(pinyin, word, Math.Max(10, weight));
                weight -= step;
            }
        }
    }

    private const string SingleSyllables = """
a:啊 阿 呵 吖 腌
ai:爱 矮 挨 哎 唉 哀 癌 艾 碍
an:安 按 暗 岸 案 俺 氨 鞍
ang:昂 肮 盎
ao:奥 傲 熬 澳 凹 袄 拗
ba:把 吧 八 爸 巴 拔 霸 罢 芭 疤 靶
bai:白 百 摆 败 拜 柏 伯 掰
ban:办 半 班 般 板 搬 版 伴 扮 拌 斑 颁
bang:帮 棒 榜 绑 傍 邦 镑 膀
bao:包 保 报 抱 宝 爆 饱 薄 暴 胞 堡 剥 豹
bei:被 北 备 背 倍 杯 悲 辈 贝 卑 碑 狈
ben:本 奔 笨 苯 夯
beng:崩 蹦 泵 绷 甭
bi:比 必 笔 闭 币 避 壁 毕 彼 鼻 逼 臂 碧 蔽 弊
bian:边 变 便 遍 编 辩 辨 扁 贬 鞭 辫
biao:表 标 飙 彪 镖
bie:别 憋 瘪 鳖
bin:宾 滨 彬 斌 濒 殡
bing:并 病 兵 冰 饼 秉 柄 屏
bo:波 博 播 拨 泊 伯 勃 脖 剥 搏 驳 玻 菠
bu:不 部 步 布 补 捕 怖 簿 哺 卜
ca:擦 嚓 拆
cai:才 菜 采 财 彩 猜 裁 材 踩 蔡
can:参 餐 残 惨 灿 惭 蚕
cang:藏 仓 苍 舱 沧
cao:草 操 曹 槽 糙 嘈
ce:测 策 侧 册 厕
ceng:曾 层 蹭
cha:查 差 茶 插 察 叉 刹 岔 诧 茬
chai:拆 柴 差 钗 豺
chan:产 缠 禅 颤 产 馋 阐 铲 搀 蝉
chang:长 常 场 厂 唱 畅 尝 偿 肠 倡 昌 敞 猖
chao:超 朝 炒 潮 抄 吵 嘲 巢 钞
che:车 彻 撤 扯 澈 掣
chen:陈 沉 晨 尘 趁 称 衬 臣 辰 辰
cheng:成 城 程 称 承 诚 乘 呈 撑 惩 澄 橙 秤
chi:吃 持 迟 池 尺 齿 翅 耻 斥 驰 痴 匙 赤
chong:重 充 冲 虫 崇 宠 涌
chou:抽 愁 臭 筹 丑 仇 酬 稠 绸 瞅
chu:出 处 初 除 触 楚 储 厨 础 畜 雏 矗
chuai:揣 踹 嘬
chuan:传 穿 船 川 串 喘 椽
chuang:创 窗 床 闯 疮
chui:吹 垂 锤 炊 捶 槌
chun:春 纯 唇 醇 蠢 椿 淳
chuo:戳 绰 辍 啜
ci:次 此 词 辞 刺 瓷 慈 磁 赐 茨 雌
cong:从 聪 匆 丛 葱 囱 淙
cou:凑 楱
cu:粗 促 醋 簇 猝
cuan:窜 篡 攒 蹿
cui:催 脆 翠 摧 粹 萃 崔 悴
cun:存 村 寸 蹲
cuo:错 措 搓 挫 撮 磋 锉
da:大 打 达 答 搭 哒 嗒 瘩
dai:带 代 待 袋 戴 呆 贷 逮 歹 殆
dan:但 单 蛋 担 淡 弹 旦 胆 诞 丹 氮 耽 惮
dang:当 党 档 挡 荡 档 铛
dao:到 道 倒 导 刀 岛 盗 稻 悼 捣 祷 叨
de:的 得 地 德
dei:得 怼
deng:等 登 灯 邓 瞪 凳 澄
di:地 第 低 底 帝 弟 递 抵 敌 滴 迪 堤 笛 缔 蒂
dian:点 电 店 典 垫 颠 殿 淀 碘 掂 惦 奠
diao:掉 调 吊 雕 钓 刁 叼 凋
die:跌 叠 爹 蝶 碟 谍 迭
ding:定 顶 订 丁 盯 钉 鼎 叮 锭
diu:丢 铥
dong:动 东 懂 冬 洞 董 冻 栋 咚
dou:都 斗 豆 抖 兜 陡 逗 痘
du:度 读 独 都 毒 堵 督 渡 肚 杜 赌 妒 镀
duan:段 短 断 端 锻 缎 煅
dui:对 队 堆 兑 敦
dun:顿 盾 蹲 吨 敦 钝 炖 囤
duo:多 夺 躲 朵 堕 舵 剁 哆 踱
e:额 恶 饿 俄 鹅 哦 呃 扼 遏 鄂 讹
ei:诶 欸
en:恩 嗯 摁
er:而 二 儿 尔 耳 饵 贰
fa:发 法 罚 乏 伐 阀 筏 砝
fan:反 饭 翻 范 烦 繁 返 泛 犯 凡 贩 帆 番 蕃
fang:方 放 房 防 访 仿 芳 妨 坊 纺 肪
fei:非 费 飞 肥 废 肺 菲 匪 沸 啡 诽
fen:分 份 粉 纷 奋 愤 氛 芬 粪 焚 坟
feng:风 封 丰 峰 疯 缝 奉 凤 逢 锋 讽 蜂 枫
fo:佛
fou:否 缶
fu:服 复 副 付 负 富 府 夫 妇 附 符 扶 浮 幅 福 腹 覆 肤 辅 赴 腐 赋 傅 伏 孵
ga:嘎 尬 噶 咖
gai:该 改 概 盖 钙 丐 溉
gan:干 感 敢 赶 甘 肝 杆 柑 尴 竿 橄
gang:刚 钢 港 岗 纲 杠 缸 肛
gao:高 告 搞 稿 糕 膏 羔 镐 皋
ge:个 各 歌 格 哥 割 隔 阁 革命 鸽 葛 戈 搁 咯
gei:给
gen:跟 根 亘 艮
geng:更 耕 梗 耿 颈 庚 羹
gong:工 公 功 共 供 宫 攻 贡 弓 恭 巩 拱 龚
gou:够 构 购 狗 沟 勾 钩 垢 苟
gu:古 股 顾 固 故 估 骨 谷 鼓 孤 姑 雇 辜 菇 咕 蛊
gua:挂 瓜 刮 寡 卦 褂
guai:怪 乖 拐
guan:关 管 观 官 馆 惯 贯 冠 灌 罐 棺 莞
guang:光 广 逛 咣 胱
gui:规 贵 归 鬼 轨 柜 跪 桂 硅 龟 闺 瑰
gun:滚 棍 辊 磙
guo:国 过 果 锅 郭 裹 廓 聒
ha:哈 蛤 铪
hai:还 海 害 孩 嗨 咳 亥 骇 骸
han:汉 含 寒 喊 汗 旱 涵 罕 焊 憾 撼 汉 函 韩 酣
hang:行 航 杭 夯 巷
hao:好 号 毫 耗 豪 浩 皓 嚎 壕 郝
he:和 河 合 喝 何 核 盒 荷 贺 赫 鹤 呵 禾 褐 壑
hei:黑 嘿 嗨
hen:很 恨 狠 痕
heng:横 恒 衡 哼 亨
hong:红 洪 宏 轰 哄 虹 鸿 烘 弘
hou:后 候 猴 厚 喉 吼 侯 逅
hu:户 护 互 湖 呼 虎 忽 胡 糊 壶 狐 弧 沪 蝴 唬
hua:化 话 花 画 划 华 滑 哗 猾 桦
huai:坏 怀 淮 槐 踝
huan:换 环 还 欢 缓 患 唤 幻 焕 宦 痪 涣
huang:黄 慌 皇 荒 晃 谎 煌 凰 簧 恍
hui:会 回 汇 恢 惠 灰 挥 毁 慧 绘 悔 辉 徽 晦 贿 卉 秽
hun:婚 混 魂 昏 浑 荤
huo:活 火 或 获 货 伙 惑 霍 豁 祸 藿
ji:及 机 极 级 集 记 计 己 既 际 纪 基 技 积 击 鸡 激 绩 急 寄 继 季 剂 寂 籍 济 挤 忌 祭 疾 肌 矶 辑
jia:家 加 价 架 假 驾 佳 夹 嘉 嫁 稼 茄 颊 贾 钾
jian:见 间 件 建 简 坚 检 减 尖 监 健 剑 键 渐 兼 荐 剪 煎 鉴 践 箭 艰 碱 拣 舰 肩 茧 贱
jiang:将 讲 降 江 奖 强 姜 疆 僵 浆 酱 匠 蒋
jiao:叫 教 交 较 觉 角 脚 胶 焦 骄 搅 娇 缴 郊 浇 狡 饺 轿 矫 嚼
jie:接 结 节 解 界 姐 借 介 街 阶 杰 洁 戒 届 截 竭 捷 揭 皆 睫 劫
jin:进 金 近 今 尽 仅 紧 禁 斤 津 筋 锦 晋 浸 劲 巾 谨 烬
jing:经 精 警 景 静 境 镜 竞 京 净 惊 敬 径 晶 井 睛 颈 靖 鲸 茎 荆
jiong:窘 炯 迥
jiu:就 久 九 救 旧 酒 究 纠 舅 揪 灸 疚 鸠
ju:具 局 举 句 据 剧 距 聚 拒 巨 居 俱 惧 拘 菊 锯 橘 矩 鞠 驹
juan:卷 捐 倦 圈 眷 绢 鹃
jue:决 觉 绝 掘 崛 爵 诀 倔 嚼 攫
jun:军 均 君 俊 菌 峻 骏 郡 钧
ka:卡 咖 喀 咔
kai:开 凯 慨 楷 揩 铠
kan:看 刊 砍 堪 勘 坎 侃 瞰
kang:抗 康 扛 慷 炕 亢 糠
kao:考 靠 烤 拷 铐 尻
ke:可 科 课 客 刻 克 颗 渴 咳 壳 棵 苛 磕 柯 恪
ken:肯 啃 恳 垦
keng:坑 吭 铿
kong:空 控 恐 孔 倥
kou:口 扣 抠 寇 叩 蔻
ku:苦 哭 库 酷 裤 枯 窟 骷
kua:跨 夸 垮 挎 胯
kuai:快 块 会 筷 脍 蒯
kuan:款 宽 髋
kuang:况 矿 框 狂 旷 筐 眶 诳
kui:亏 愧 溃 窥 魁 馈 盔 奎 葵 匮
kun:困 昆 捆 坤 鲲 廓
kuo:扩 阔 括 廓
la:拉 啦 辣 蜡 腊 垃圾 喇 落 邋
lai:来 赖 莱 睐 籁
lan:兰 蓝 烂 栏 拦 懒 览 篮 缆 揽 滥 婪 澜
lang:浪 狼 朗 廊 郎 琅 榔 螂
lao:老 劳 牢 捞 佬 姥 烙 涝 酪 唠
le:了 乐 勒 肋 嘞
lei:类 累 雷 泪 勒 垒 蕾 擂 肋 磊
leng:冷 愣 棱 楞
li:里 力 理 利 立 离 李 历 礼 例 丽 励 厉 粒 璃 黎 莉 厘 梨 狸 隶 漓 栗 砾 鲤 篱
lia:俩
lian:连 联 脸 练 恋 链 莲 廉 怜 炼 敛 殓 镰
liang:两 量 亮 良 凉 梁 粮 辆 谅 晾 酿 靓
liao:了 料 聊 疗 辽 廖 寥 撩 燎 僚 缭
lie:列 烈 裂 猎 劣 咧 冽 趔
lin:林 临 邻 淋 琳 磷 霖 鳞 凛 吝 赁
ling:领 零 灵 令 另 龄 凌 岭 铃 菱 玲 聆 伶 羚
liu:流 留 六 刘 柳 溜 硫 榴 馏 瘤 遛
lo:咯
long:龙 隆 笼 拢 聋 垄 咙 陇 珑
lou:楼 漏 露 陋 搂 喽 篓 娄
lu:路 录 陆 露 炉 鲁 绿 鹿 卢 芦 颅 卤 赂 禄 碌 戮 麓
lv:绿 率 律 旅 虑 履 吕 铝 屡 滤 驴 缕 氯
luan:乱 卵 峦 孪 挛 鸾 銮
lue:略 掠 锊
lun:论 轮 伦 沦 仑 抡 纶
luo:落 罗 逻 络 螺 裸 洛 骆 锣 萝 摞 啰
ma:吗 妈 马 码 麻 骂 嘛 玛 蚂 抹 摩
mai:买 卖 迈 麦 埋 脉 霾
man:满 慢 漫 蛮 瞒 曼 馒 蔓 谩 鳗
mang:忙 盲 茫 芒 莽 氓 蟒
mao:毛 猫 冒 贸 帽 矛 茂 貌 锚 茅 卯 铆 耄
me:么 嚒
mei:没 每 美 妹 媒 眉 煤 梅 枚 霉 魅 昧 媚 镁
men:们 门 闷 焖 扪
meng:梦 猛 蒙 盟 萌 孟 朦 锰 懵
mi:米 密 秘 迷 蜜 弥 谜 眯 觅 靡 泌 幂 糜
mian:面 免 眠 绵 棉 勉 缅 冕 娩
miao:秒 妙 描 苗 庙 瞄 渺 藐 缈
mie:灭 蔑 咩 篾
min:民 敏 悯 闽 抿 皿 泯 珉
ming:明 名 命 鸣 铭 冥 茗 瞑
miu:谬 缪
mo:没 模 摸 末 莫 默 磨 魔 墨 膜 抹 陌 脉 沫 漠 蘑 寞
mou:某 谋 牟 眸 缪
mu:目 木 母 幕 墓 牧 慕 暮 姆 募 穆 拇 沐 钼
na:那 拿 哪 纳 呐 钠 娜 捺
nai:奶 耐 奈 乃 氖 萘
nan:难 男 南 楠 喃 腩 囡
nang:囊 攮 囔
nao:脑 闹 恼 挠 瑙 垴 淖
ne:呢 哪 呐
nei:内 哪 馁
nen:嫩 恁
neng:能
ni:你 呢 泥 拟 逆 尼 匿 腻 溺 霓 妮 倪
nian:年 念 粘 捻 碾 撵 黏 廿
niang:娘 酿
niao:鸟 尿 袅 溺
nie:捏 聂 孽 镊 涅 啮 镍
nin:您 恁
ning:宁 凝 拧 柠 咛 狞
niu:牛 扭 纽 钮 拗 妞 谬
nong:农 弄 浓 脓 侬
nou:耨
nu:努 怒 奴 弩 努
nv:女 钕 衄
nuan:暖
nue:虐 疟
nuo:诺 挪 糯 懦 娜
o:哦 噢 喔
ou:欧 偶 呕 藕 殴 鸥 讴 沤
pa:怕 爬 趴 啪 帕 扒 耙 琶
pai:排 派 拍 牌 徘 湃 哌
pan:判 盘 盼 攀 叛 畔 潘 番 磐
pang:旁 胖 庞 磅 膀 滂 螃
pao:跑 泡 炮 抛 袍 刨 咆 庖
pei:配 培 陪 赔 佩 沛 胚 裴 呸
pen:喷 盆 溢
peng:碰 朋 捧 膨 彭 棚 蓬 鹏 烹 澎 硼 抨
pi:批 皮 疲 脾 匹 辟 劈 屁 啤 披 披 僻 痞 琵 屁 媲
pian:片 偏 篇 骗 便 翩 扁 骈
piao:票 飘 漂 嫖 瓢 剽 缥
pie:撇 瞥 苤
pin:品 拼 贫 频 聘 乒 嫔 濒
ping:平 评 瓶 凭 屏 苹 坪 乒 萍 枰
po:破 迫 颇 坡 婆 泼 泊 魄 粕 珀
pou:剖 裒
pu:普 铺 扑 谱 葡 朴 蒲 瀑 仆 菩 堡 埔 曝
qi:起 其 期 气 企 七 器 汽 奇 齐 弃 启 妻 旗 棋 骑 欺 漆 戚 凄 祈 歧 栖 岂 泣 契 砌 琪
qia:恰 掐 洽 卡 髂
qian:前 钱 千 签 欠 浅 牵 迁 潜 谦 铅 遣 谴 嵌 歉 乾 虔 倩 钳 黔
qiang:强 抢 墙 枪 腔 呛 羌 锵 襁
qiao:桥 巧 敲 悄 瞧 翘 乔 侨 壳 撬 鞘 峭 窍 俏
qie:切 且 窃 怯 茄 契 惬 锲
qin:亲 勤 琴 侵 秦 钦 禽 寝 芹 沁 擒 揿
qing:请 情 清 青 轻 庆 倾 晴 氢 擎 卿 氰 蜻 顷
qiong:穷 琼 穹 邛 蛩
qiu:求 球 秋 丘 囚 酋 邱 蚯 裘
qu:去 取 区 趣 曲 驱 趋 渠 屈 娶 躯 祛 蛆 岖 龋
quan:全 权 圈 劝 泉 拳 券 犬 痊 诠 蜷 颧
que:确 却 缺 雀 瘸 鹊 榷 阙
qun:群 裙 逡
ran:然 燃 染 冉 髯 苒
rang:让 嚷 壤 攘 瓤 穰
rao:绕 扰 饶 娆 荛
re:热 惹 喏
ren:人 认 任 忍 仁 刃 韧 妊 纫 稔
reng:仍 扔
ri:日
rong:容 融 荣 溶 绒 熔 蓉 冗 戎 茸 榕
rou:肉 柔 揉 蹂 鞣
ru:如 入 乳 儒 辱 茹 汝 褥 濡 蠕
ruan:软 阮 朊
rui:瑞 锐 睿 蕊 芮 蕤
run:润 闰
ruo:若 弱 偌 箬
sa:撒 洒 萨 飒 仨 卅
sai:赛 塞 腮 鳃 噻
san:三 散 伞 叁 糁
sang:丧 桑 嗓 搡 颡
sao:扫 骚 嫂 搔 噪 臊 缫
se:色 涩 瑟 塞 啬 铯
sen:森 襂
seng:僧
sha:杀 沙 傻 啥 纱 刹 厦 煞 砂 莎 鲨
shai:晒 筛 色
shan:山 善 闪 删 衫 扇 擅 陕 杉 珊 膳 煽 赡 缮 栅 苫
shang:上 商 伤 尚 赏 晌 裳 汤 熵
shao:少 烧 稍 绍 哨 勺 邵 梢 捎 芍 韶
she:社 设 射 摄 涉 舍 蛇 舌 奢 赦 赊 慑 麝
shei:谁
shen:身 深 什 神 申 审 伸 甚 慎 肾 沈 渗 绅 呻 婶 参 莘
sheng:生 声 省 胜 升 剩 盛 圣 绳 牲 甥 笙
shi:是 时 事 实 十 使 市 师 世 试 式 示 视 始 室 适 势 识 失 施 史 士 诗 湿 石 拾 氏 食 释 誓 逝 驶 狮 饰 尸 屎
shou:手 受 收 首 守 售 授 寿 瘦 兽 狩 绶
shu:书 数 树 属 术 述 输 熟 叔 舒 殊 署 鼠 蔬 疏 竖 暑 束 枢 梳 淑 赎 塾 蜀
shua:刷 耍 唰
shuai:率 帅 摔 衰 甩 蟀
shuan:栓 拴 涮 闩
shuang:双 爽 霜 孀
shui:水 谁 税 睡 说 吮
shun:顺 瞬 吮 舜
shuo:说 硕 烁 朔 铄
si:思 司 四 死 似 丝 私 寺 斯 撕 饲 肆 伺 巳 嘶 祀 嗣
song:送 松 宋 颂 耸 讼 诵 怂 凇
sou:搜 艘 嗽 叟 薮 馊 飕
su:速 素 苏 诉 宿 俗 塑 肃 酥 粟 溯 缩 簌
suan:算 酸 蒜 狻
sui:随 岁 碎 虽 遂 髓 穗 隧 祟 绥
sun:损 孙 笋 榫 隼 荪
suo:所 缩 索 锁 梭 唆 琐 蓑 嗦
ta:他 她 它 踏 塔 塌 榻 獭 拓 沓
tai:台 太 态 抬 泰 胎 苔 汰 肽 钛
tan:谈 探 弹 坦 叹 碳 炭 摊 贪 坛 潭 痰 毯 谭 瘫 檀
tang:堂 唐 糖 躺 汤 趟 烫 塘 倘 淌 膛 棠
tao:讨 套 逃 陶 淘 桃 涛 滔 掏 萄 叨 饕
te:特 忒 铽 慝
teng:疼 腾 藤 誊 滕
ti:提 体 题 替 梯 踢 剔 啼 蹄 屉 惕 涕 剃 锑
tian:天 田 填 甜 添 舔 恬 腆 滇
tiao:条 调 跳 挑 眺 迢 苕 笤
tie:贴 铁 帖 餮
ting:听 停 厅 庭 挺 亭 艇 汀 廷 婷 烃
tong:同 通 统 痛 铜 桶 童 筒 桐 瞳 彤 捅 恸
tou:头 投 透 偷 骰
tu:图 土 突 途 徒 涂 吐 兔 屠 凸 秃 荼
tuan:团 湍 抟 疃
tui:推 退 腿 颓 褪 蜕 忒
tun:吞 屯 囤 豚 臀 褪
tuo:托 脱 拖 妥 拓 驼 陀 椭 唾 鸵 坨 沱
wa:挖 瓦 娃 哇 蛙 洼 袜 娲
wai:外 歪 崴
wan:完 万 晚 玩 湾 弯 碗 挽 顽 腕 婉 宛 烷 惋 豌 丸
wang:王 网 望 往 忘 亡 旺 妄 汪 枉 罔 魍
wei:为 位 未 维 委 围 危 卫 味 威 伟 微 唯 违 尾 喂 伪 胃 纬 谓 慰 畏 萎 苇 巍 蔚 魏
wen:文 问 稳 温 闻 吻 纹 蚊 紊 雯 瘟
weng:翁 嗡 瓮 蓊
wo:我 握 窝 卧 涡 沃 蜗 喔 斡
wu:无 五 物 务 屋 舞 误 午 伍 武 恶 雾 污 悟 吴 乌 捂 巫 侮 坞 钨 芜 勿 戊
xi:西 系 息 希 习 喜 细 戏 吸 析 席 稀 溪 锡 惜 夕 袭 悉 昔 膝 熄 熙 犀 隙 媳 晰 曦 洗 徙
xia:下 夏 吓 峡 狭 瞎 霞 虾 辖 暇 匣 侠 瑕 厦
xian:现 先 线 县 限 显 险 献 鲜 闲 贤 嫌 弦 仙 衔 掀 纤 咸 馅 腺 宪 陷 羡 娴 舷
xiang:想 向 象 项 像 相 响 香 乡 享 详 箱 降 翔 祥 巷 橡 厢 镶 湘
xiao:小 笑 校 效 消 销 晓 肖 削 孝 萧 哮 啸 宵 硝 嚣 潇 箫
xie:些 写 协 谢 鞋 血 携 歇 邪 斜 泄 卸 械 屑 胁 谐 蟹 懈 亵 楔
xin:新 心 信 薪 欣 辛 锌 芯 馨 鑫 衅
xing:行 性 星 形 兴 型 醒 姓 幸 刑 杏 腥 猩 邢 悻
xiong:雄 兄 胸 凶 熊 汹 匈
xiu:修 休 秀 绣 臭 羞 锈 朽 袖 嗅 宿
xu:需 许 续 须 序 虚 宣 徐 蓄 叙 绪 畜 吁 恤 旭 酗 婿 絮 墟
xuan:选 宣 旋 悬 轩 喧 炫 渲 绚 玄 癣 券
xue:学 雪 血 削 穴 薛 靴 谑
xun:寻 训 讯 迅 循 询 巡 旬 勋 熏 驯 殉 逊 汛 荀
ya:压 亚 呀 牙 押 雅 鸭 鸦 芽 崖 哑 涯 丫 讶 衙 轧
yan:眼 研 言 严 演 验 沿 烟 颜 延 炎 盐 岩 燕 厌 宴 掩 咽 艳 雁 彦 淹 阎 焰 檐 砚 堰 衍
yang:样 阳 养 央 扬 杨 洋 羊 氧 仰 痒 漾 殃 秧 鸯 佯
yao:要 药 摇 咬 遥 耀 邀 腰 窑 谣 姚 妖 尧 舀 钥 夭 吆
ye:也 业 夜 页 爷 野 叶 液 耶 冶 咽 掖 拽 腋
yi:一 以 已 意 义 议 易 医 艺 移 异 依 益 亿 遗 疑 仪 宜 译 亦 翼 忆 椅 疫 抑 仪 衣 乙 艺 毅 逸 夷 姨 蚁 谊 溢 诣
yin:因 音 引 银 印 阴 隐 饮 吟 姻 茵 荫 殷 瘾 淫 尹
ying:应 影 营 迎 英 硬 映 赢 盈 鹰 樱 婴 莹 颖 萦 荧 蝇 瑛
yo:哟 唷
yong:用 永 拥 勇 涌 泳 佣 庸 雍 踊 咏 甬
you:有 又 由 游 油 友 优 邮 犹 幼 诱 忧 幽 悠 尤 佑 釉 铀 柚 黝
yu:于 与 育 语 预 域 遇 鱼 宇 羽 玉 雨 余 欲 愈 娱 狱 誉 裕 愚 渔 愉 寓 郁 喻 御 愈 吁 俞 逾 芋 榆 禹
yuan:元 员 原 院 愿 远 源 园 缘 圆 援 怨 袁 渊 冤 苑 猿 媛 鸳
yue:月 越 约 跃 阅 乐 岳 悦 曰 粤 钥 岳
yun:运 云 允 均 晕 韵 孕 蕴 匀 陨 芸 耘 熨
za:杂 砸 咋 扎 匝 咂
zai:在 再 载 灾 栽 宰 仔 崽
zan:赞 咱 暂 攒 簪 昝
zang:脏 葬 藏 赃 奘
zao:早 造 遭 噪 燥 枣 灶 澡 糟 凿 躁 皂 蚤 藻
ze:则 责 择 泽 啧 仄 迮
zei:贼
zen:怎 谮
zeng:增 曾 赠 憎 甑 锃
zha:扎 炸 查 渣 闸 眨 榨 诈 栅 咋 札 乍 轧
zhai:摘 债 窄 宅 斋 侧 寨 祭
zhan:展 战 站 占 斩 沾 粘 盏 瞻 绽 湛 颤 毡 栈 詹
zhang:长 张 章 掌 涨 账 丈 障 帐 胀 仗 彰 樟 杖 瘴
zhao:找 照 招 着 召 朝 赵 兆 罩 沼 肇 爪 诏
zhe:这 者 着 折 哲 遮 浙 辙 蔗 蛰 辄 锗 褶
zhei:这
zhen:真 针 阵 镇 震 振 珍 诊 枕 帧 贞 侦 斟 臻 甄 疹
zheng:正 政 整 证 争 征 郑 挣 症 睁 蒸 筝 铮 帧
zhi:之 只 知 制 直 指 治 职 质 至 志 置 支 值 织 纸 止 址 执 致 智 植 枝 脂 汁 芝 肢 秩 滞 掷 挚 稚 侄 殖 峙 炙
zhong:中 种 重 众 终 钟 忠 仲 衷 肿 冢 盅
zhou:周 州 洲 昼 轴 舟 皱 骤 咒 粥 肘 宙 帚
zhu:主 住 注 助 著 逐 筑 祝 猪 柱 珠 煮 株 驻 铸 嘱 瞩 朱 竹 烛 诸 贮 蛛 蛀 拄 渚
zhua:抓 爪 挝
zhuai:拽 曳 嘬
zhuan:转 专 传 赚 砖 撰 篆 啭
zhuang:装 状 壮 撞 庄 妆 桩 幢
zhui:追 坠 缀 锥 赘 椎 惴
zhun:准 谆 屯 肫
zhuo:桌 捉 卓 浊 酌 啄 著 着 灼 拙 茁 琢 擢
zi:自 子 字 资 紫 姿 滋 咨 仔 兹 籽 姊 梓 吱 渍 恣
zong:总 宗 综 纵 踪 棕 粽 鬃
zou:走 奏 揍 邹 骤 诹
zu:组 足 族 祖 阻 租 卒 诅 俎
zuan:钻 攒 纂 攥
zui:最 嘴 罪 醉 咀 觜
zun:尊 遵 樽 鳟 噂
zuo:作 做 坐 座 左 昨 佐 琢 撮 凿 祚 酢
""";

    private const string CommonPhrases = """
# 高频日常问候与交流
biru:比如 比喻 譬如
raner:然而
lingwai:另外
tongshi:同时 同事
shouxian:首先
qici:其次
zongzhi:总之
shijishang:实际上
zongeryanzhi:总而言之
yibanlaishuo:一般来说
fanzheng:反正
jiushi:就是
yexu:也许
huoxu:或许
ganghao:刚好
zhenghao:正好
nihao:你好 拟好 你好呀
ninhao:您好
zaoshanghao:早上好
wanshanghao:晚上好
xiexie:谢谢 感谢 写写
bukeqi:不客气
duibuqi:对不起
meiguanxi:没关系
zaijian:再见
qingwen:请问
mafanni:麻烦你
xinku:辛苦 辛苦了
xinkule:辛苦了
haode:好的
meiwenti:没问题
keyi:可以 可疑 刻意
bukeyi:不可以
xuyao:需要
buxuyao:不需要
zhidao:知道
buzhidao:不知道
mingbai:明白
lijie:理解
tongyi:同意
queren:确认
queding:确定
quxiao:取消
baocun:保存
shanchu:删除
xiugai:修改
bianji:编辑
fuzhi:复制
zhantie:粘贴
sousuo:搜索
chazhao:查找
tijiao:提交
fabu:发布
gengxin:更新
anzhuang:安装
xiezai:卸载
qidong:启动
guanbi:关闭
chongqi:重启
tuichu:退出

# 常用代词、连词、副词与高频双字词
women:我们
nimen:你们
tamen:他们 她们 它们
ziji:自己
dajia:大家
bieren:别人
zheli:这里
nali:那里 哪里
shenme:什么
weishenme:为什么
zenme:怎么
zenmeyang:怎么样
duoshao:多少
jige:几个
shihou:时候
xianzai:现在
jintian:今天
mingtian:明天
zuotian:昨天
gangcai:刚才
mashang:马上
yihou:以后
yiqian:以前
yijing:已经
zhengzai:正在
yizhizai:一直在
yizhi:一直 一致 抑制
yiban:一般 一半 一班
yiqi:一起 仪器 遗弃
yiding:一定
yixia:一下 以下
yixie:一些
yiwei:以为 一位
yinwei:因为
suoyi:所以
danshi:但是
ruguo:如果
suiran:虽然
erqie:而且
huozhe:或者
haishi:还是 忽视
buguo:不过
ranhou:然后
zhiyou:只有 挚友
zhiyao:只要 制药
jiran:既然
jishi:即使 及时 计时
wulun:无论
yinwei:因为
meiyou:没有
bushi:不是
kending:肯定
keneng:可能
yinggai:应该
bixu:必须 必需
xuyao:需要
xiwang:希望
juede:觉得
renwei:认为
xiangxin:相信
faxian:发现
kaishi:开始
jieshu:结束
wancheng:完成
jixu:继续
tingzhi:停止
jinxing:进行
shiyong:使用 实用 试用
xuanze:选择
tigong:提供
zhichi:支持 主持
bangzhu:帮助
jiejue:解决
chuli:处理
jiancha:检查
ceshi:测试
yanzheng:验证
tiaoshi:调试
youhua:优化
shengji:升级
peizhi:配置
shezhi:设置
tiaozheng:调整
guanli:管理
kongzhi:控制
lianjie:连接
qiehuan:切换
zhanshi:展示 暂时 战士
xianshi:显示 现实 限时
yincang:隐藏
dakai:打开
xinjian:新建 信件
chuangjian:创建
shengcheng:生成
daochu:导出
daoru:导入
xiazai:下载
shangchuan:上传
fasong:发送
jieshou:接收 接受
fanhui:返回
tiaozhuan:跳转
shuaxin:刷新
jiazai:加载
huancun:缓存
tongbu:同步
yibu:异步 一步
bingfa:并发
xiancheng:线程
jincheng:进程
neicun:内存
yingpan:硬盘
wangluo:网络
duanwang:断网
lianwang:联网
chaoshi:超时 超市
yanchi:延迟
liuchang:流畅
kadun:卡顿
wending:稳定
anquan:安全
gaoxiao:高效
qingliang:轻量
jianjie:简洁 简介
fangbian:方便
kuaisu:快速
shishi:实时 实施 事实
zidong:自动
shoudong:手动
moren:默认
zidingyi:自定义

# 办公、编程与输入法高频词
shurufa:输入法
kuaijiejian:快捷键
houxuanci:候选词
houxuanlan:候选栏
changyongci:常用词
gaopinci:高频词
reci:热词
ciku:词库
yunciku:云词库
bendiciku:本地词库
xitongtuopan:系统托盘
kaijiziqi:开机自启
guangbiao:光标
jiaodian:焦点
xuanfuchuang:悬浮窗
zhongwen:中文
yingwen:英文
zhongyingwen:中英文
daxiaoxie:大小写
pinyin:拼音
quanpin:全拼
jianpin:简拼
shangping:上屏
fanye:翻页
daima:代码
chengxu:程序
ruanjian:软件
yingyong:应用
xitong:系统
chuangkou:窗口
jiemian:界面
anniu:按钮
shurukuang:输入框
jishiben:记事本
liulanqi:浏览器
wendang:文档
biaoge:表格
wenjian:文件
wenjianjia:文件夹
mulu:目录
lujing:路径
shuju:数据
shujuku:数据库
jiekou:接口
fuwuqi:服务器
kehuduan:客户端
qianduan:前端
houduan:后端
kaifa:开发
sheji:设计
jiagou:架构
mokuai:模块
gongneng:功能
xuqiu:需求
fangan:方案
wenti:问题
cuowu:错误
yichang:异常
rizhi:日志
banben:版本
xiangmu:项目
gongcheng:工程
bianyi:编译
goujian:构建
bushu:部署
yunxing:运行
xingneng:性能
tiyan:体验
yonghu:用户
mima:密码
zhanghao:账号
denglu:登录
zhuce:注册
quanxian:权限
rengongzhineng:人工智能
damoxing:大模型
jiqixuexi:机器学习
shenduxuexi:深度学习
zhinengti:智能体
yunjisuan:云计算
keshihua:可视化
zidonghua:自动化
kaiyuan:开源
chajian:插件
gongju:工具
pingtai:平台
shengtai:生态
chanping:产品
chanpin:产品
yunying:运营
shichang:市场
tuandui:团队
gongsi:公司
gongzuo:工作
xuexi:学习
shenghuo:生活
shijian:时间
difang:地方
shijie:世界
zhongguo:中国
beijing:北京
shanghai:上海
guangzhou:广州
shenzhen:深圳
hangzhou:杭州
chengdu:成都
nanjing:南京
wuhan:武汉
xian:西安
chongqing:重庆
suzhou:苏州
tianjin:天津

# 高频日常动词与名词
kanjian:看见
tingshuo:听说
gaosu:告诉
huida:回答
taolun:讨论
goutong:沟通
jiaoliu:交流
hezuo:合作
anpai:安排
jihua:计划
zhunbei:准备
kaolv:考虑
jueding:决定
jianyi:建议
tixing:提醒
zhuyi:注意
guanxin:关心
danxin:担心
fangxin:放心
kaixin:开心
gaoxing:高兴
manyi:满意
xihuan:喜欢
ganxie:感谢
baoqian:抱歉
buhaoyisi:不好意思
qishi:其实 骑士 启示
dagai:大概
chaobuduo:差不多
chabuduo:差不多
haoxiang:好像
sihu:似乎
yuanlai:原来
huran:忽然
turan:突然
zhujian:逐渐
manman:慢慢
gankuai:赶快
jinliang:尽量
jinkuai:尽快
zuihao:最好
zuihou:最后
zuijin:最近
zuichu:最初
diyi:第一
dier:第二
disan:第三
qita:其他 其它
suoyou:所有
quanbu:全部
bufen:部分
meige:每个
renhe:任何
xiangtong:相同
butong:不同
leisi:类似
tebie:特别
feichang:非常
shifen:十分
xiangdang:相当
bijiao:比较
gengjia:更加
wanquan:完全
jiben:基本
jibenshang:基本上
zhuyao:主要
zhongyao:重要
biyao:必要
heshi:合适 核实
zhengque:正确
zhengchang:正常
jiandan:简单
fuza:复杂
rongyi:容易
kunnan:困难
qingchu:清楚
mingque:明确
xiangxi:详细
juti:具体
zhijie:直接
jianjie:简洁 间接
youxiao:有效
wuxiao:无效
chenggong:成功
shibai:失败
chifan:吃饭
heshui:喝水
shuijiao:睡觉
qichuang:起床
shangban:上班
xiaban:下班
jiaban:加班
xiuxi:休息
fangjia:放假
lvyou:旅游
yundong:运动
duanlian:锻炼
kanshu:看书
dianying:电影
yinyue:音乐
youxi:游戏
shouji:手机 收集
diannao:电脑
jianpan:键盘
shubiao:鼠标
pingmu:屏幕
erji:耳机
chongdian:充电
tianqi:天气
taiyang:太阳
xiayu:下雨
""";

    private const string CommonInitials = """
# 高频简拼（声母缩写）快速置顶
rgzn:人工智能
dmx:大模型
srf:输入法
kjj:快捷键
mwt:没问题
bkq:不客气
dbq:对不起
mgx:没关系
bhys:不好意思
xkl:辛苦了
zsh:早上好
wsh:晚上好
wsm:为什么
zmy:怎么样
bzd:不知道
nh:你好
jsb:记事本
llq:浏览器
sjk:数据库
fwq:服务器
khd:客户端
xtp:系统托盘
kjzq:开机自启
hxc:候选词
hxl:候选栏
cyc:常用词
gpc:高频词
zyw:中英文
dxx:大小写
znt:智能体
jqxx:机器学习
sdxx:深度学习
yjs:云计算
ksh:可视化
zdh:自动化
sjh:手机号
sfz:身份证
yhk:银行卡
wx:微信
zfb:支付宝
gwc:购物车
bgs:办公室
txl:通讯录
jqr:机器人
zg:中国
bj:北京
sh:上海
gz:广州
sz:深圳
hz:杭州
cd:成都
wh:武汉
nj:南京
cq:重庆
""";
}
