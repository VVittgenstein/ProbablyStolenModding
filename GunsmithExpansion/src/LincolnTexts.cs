using System.Collections.Generic;
using static GunsmithExpansion.G009UISystems;

namespace GunsmithExpansion
{
    internal static class LincolnTexts
    {
        internal sealed class Line
        {
            internal readonly string Zh;
            internal readonly string En;

            internal Line(string zh, string en)
            {
                Zh = zh;
                En = en;
            }

            internal string Get()
            {
                return Text.Pick(Zh, En);
            }

            internal string Format(params object[] args)
            {
                return string.Format(Get(), args);
            }
        }

        private static Line L(string zh, string en)
        {
            return new Line(zh, en);
        }

        // Section 0: names and short texts.
        internal static readonly Line Yuri = L("尤里·林肯", "Yuri Lincoln");
        internal static readonly Line Ava = L("艾娃·林肯", "Ava Lincoln");
        internal static readonly Line ShopName = L("林肯军火行", "Lincoln Arms");
        internal static readonly Line CardName = L("林肯军火行名片", "Lincoln Arms Business Card");
        internal static readonly Line CardDescription = L("货运区后街四号窗的通行名片。双击查看卡面。",
            "Pass card for window four on the back street of the freight district. Double-click to look at the card.");
        internal static readonly Line CardDescriptionPhone = L("货运区后街四号窗的通行名片，专线电话 3955。双击查看卡面。",
            "Pass card for window four on the back street of the freight district, direct line 3955. Double-click to look at the card.");
        internal static readonly Line PartsBoxName = L("退休枪匠的配件箱", "Retired Gunsmith's Parts Box");
        internal static readonly Line PartsBoxDescription = L("退休枪匠打包封存的一箱闲置改件，内含 4 件随机枪械配件。双击拆封取出。",
            "A sealed box of spare parts the retired gunsmith packed up, with 4 random gun mods inside. Double-click to open it and take them out.");
        internal static readonly Line GunBoxName = L("退休枪匠的{0}箱", "Retired Gunsmith's Box ({0})");
        internal static readonly Line GunBoxDescription = L("退休枪匠从旧藏里摸出的一把{0}，成色随机。双击拆封取出。",
            "A gun ({0}) the retired gunsmith dug out of his old collection, in random condition. Double-click to open it and take it out.");
        internal static readonly Line MaterialBoxName = L("退休枪匠的材料箱", "Retired Gunsmith's Materials Box");
        internal static readonly Line MaterialBoxDescription = L("退休枪匠从工作台下搜罗的一箱修枪耗材，内含 6 份随机维修材料。双击拆封取出。",
            "A box of repair supplies the retired gunsmith scraped together from under his workbench, with 6 random repair materials inside. Double-click to open it and take them out.");

        internal static readonly Line[] StatusLine =
        {
            L("林肯军火行 · 好感度 {0}（Lv.0 新客 · 下一档 10）", "Lincoln Arms · Favor {0} (Lv.0 new customer · next level at 10)"),
            L("林肯军火行 · 好感度 {0}（Lv.1 常客 · 电话 3955 已开通 · 下一档 30）", "Lincoln Arms · Favor {0} (Lv.1 regular · phone 3955 open · next level at 30)"),
            L("林肯军火行 · 好感度 {0}（Lv.2 熟客 · 全店 95 折 · 下一档 60）", "Lincoln Arms · Favor {0} (Lv.2 familiar face · 5% off everything · next level at 60)"),
            L("林肯军火行 · 好感度 {0}（Lv.3 密友 · 全店 92 折 · 下一档 100）", "Lincoln Arms · Favor {0} (Lv.3 close friend · 8% off everything · next level at 100)"),
            L("林肯军火行 · 好感度 {0}（Lv.4 搭档 · 全店 90 折 · 已满级）", "Lincoln Arms · Favor {0} (Lv.4 partner · 10% off everything · top level)"),
        };

        // Index 1 to 4; 0 is not notified.
        internal static readonly Line[] LevelNotice =
        {
            null,
            L("林肯军火行好感度达到 Lv.1：已开通订货专线 3955，解锁新一批商品。",
                "Lincoln Arms favor reached Lv.1: the order line 3955 is open, and a new batch of goods is unlocked."),
            L("林肯军火行好感度达到 Lv.2：全店与电话享 95 折，解锁军规货源与极佳成色枪械。",
                "Lincoln Arms favor reached Lv.2: 5% off in the shop and on the phone; military-grade goods and guns in excellent condition are unlocked."),
            L("林肯军火行好感度达到 Lv.3：全店与电话享 92 折，解锁全新成色枪械与高阶配件。",
                "Lincoln Arms favor reached Lv.3: 8% off in the shop and on the phone; new guns and high-end gun mods are unlocked."),
            L("林肯军火行好感度达到 Lv.4：全店与电话享 90 折，全部压箱底货源已开放。",
                "Lincoln Arms favor reached Lv.4: 10% off in the shop and on the phone; every last bit of the reserved stock is open."),
        };

        // Section 1: Yuri's first visit to the player's store.
        internal static readonly Line IntroFirst = L("新开的铺子？我在街对面看了你两天，手里的活还算干净。",
            "A new shop? I've been watching you from across the street for two days. Your work is clean enough.");
        internal static readonly Line IntroSecond = L("我叫尤里·林肯。货运区后街四号窗归我管，整枪、改件、芯片、修枪耗材，只要你证照齐全，我那里都有现货。",
            "My name is Yuri Lincoln. I run window four on the back street of the freight district. Whole guns, parts, chips, repair supplies: as long as your permits are in order, I have it all in stock.");
        internal static readonly Line IntroReply = L("夜里过去看看。", "I'll come by tonight.");
        internal static readonly Line IntroCardOnCounter = L("夜里见", "See you tonight.");
        internal static readonly Line IntroCardElsewhere = L("你前柜台堆满了，名片给你放到 {0} 了。夜里见。",
            "Your front counter is full, so I put the card in {0}. See you tonight.");
        internal static readonly Line IntroNoRoom = L("你这店里连放张卡片的空儿都没有。腾个地方出来，我等着。",
            "There isn't room in here even for a card. Clear a spot, I'll wait.");
        internal static readonly Line Cleared = L("腾好了。", "There's room now.");

        // Section 2: Yuri's deliveries (index 1 to 4; 0 is not used, the phone opens at Lv.1).
        internal static readonly Line[] YuriDelivered =
        {
            null,
            L("你在电话里报的货，按时送到了，自己开箱点一下。", "The goods you ordered on the phone, right on time. Open the box and check them."),
            L("给你挑了批品相稳妥的。箱子在台面上", "I picked you a solid lot. The box is on the counter."),
            L("专线的货到了。外头巡逻队查得紧，好东西早点收进后库。", "Your order from the line is here. The patrols are strict out there; get the good stuff into the back early."),
            L("点名要的尖货，我亲自押过来的，箱子放这儿了。", "The prime goods you asked for by name. I escorted them myself; the box is right here."),
        };

        internal static readonly Line[] YuriDeliveredElsewhere =
        {
            null,
            L("你在电话里报的货送到了。前柜台没空位，给你放到 {0} 了。", "The goods you ordered on the phone are here. There was no room on the front counter, so they're in {0}."),
            L("你要的货我带来了。前头台面摆不下，替你搁在 {0} 了，抽空清点一下。", "I brought what you asked for. There was no room up front, so I left it in {0}. Count it when you have a moment."),
            L("专线的货到了。前柜台堆得太满，箱子直接给你挪去 {0} 了，早点收好。", "Your order from the line is here. The front counter is piled too high, so I moved the box to {0}. Put it away soon."),
            L("老搭档的货我亲自押来了。看你柜台忙，直接给你放进 {0} 了，一件不少。", "I brought my partner's order myself. Your counter looks busy, so it went straight into {0}. Nothing is missing."),
        };

        internal static readonly Line[] YuriNoRoom =
        {
            null,
            L("货带到了，可你店里连放箱子的空位都没有。先腾块地方，我等着。", "I've brought the goods, but there's no room for the box anywhere in your shop. Clear a space first, I'll wait."),
            L("货带到了，你这儿塞得没处下脚。腾个空位出来吧。", "The goods are here, but this place is packed to the door. Make some room."),
            L("生意不错，屋里都堆满了。箱子我先拎着，你挪块空地出来。", "Business is good, the place is full. I'll hold the box; you clear a spot."),
            L("满屋子都是货啊，老搭档。你先腾个位置，我等你。", "Goods everywhere, partner. Make a spot first, I'll wait for you."),
        };

        internal static readonly Line[] YuriDeliveryBye =
        {
            null,
            L("走了，缺货再打给我。", "I'm off. Call me when you run short."),
            L("我回后街了，有需要再联系。", "Back to the back street. Call if you need anything."),
            L("回见，铺子里还留着新货。", "See you. There's new stock waiting at the shop."),
            L("回见，老搭档。", "See you, partner."),
        };

        // Section 3: Ava's deliveries. Her introduction before the first delivery she brings to a player who never met her: [0] at
        // Lv.1, [1] from Lv.2.
        internal static readonly Line[][] AvaIntro =
        {
            new[]
            {
                L("喂，你还没见过我吧？我是艾娃·林肯，是尤里·林肯的女儿。", "Hey, you haven't met me yet, have you? I'm Ava Lincoln, Yuri Lincoln's daughter."),
                L("我爸今天歇班，把送货的活儿甩给我了。", "My dad is off today, so he dumped the deliveries on me."),
            },
            new[]
            {
                L("嘿，哥，头一回见面吧？我是尤里·林肯的女儿艾娃！", "Hey, bro, first time we meet, right? I'm Ava, Yuri Lincoln's daughter!"),
                L("常听我爸提起你的铺子。他今天歇班偷懒，差使我来给你送货啦！", "My dad talks about your shop all the time. He's taking it easy today, so he sent me with your delivery!"),
            },
        };

        internal static readonly Line[] AvaDelivered =
        {
            null,
            L("喂，开门收货啊。你订的包裹我顺路给你捎过来了，拆开核对一下。", "Hey, open up for your delivery. I brought the package you ordered on my way; open it and check."),
            L("嘿，哥，你的件到啦！我爸在家歇着差使我跑腿，搁台面上啦！", "Hey, bro, your package is here! My dad is resting at home and sent me running. It's on the counter!"),
            L("嘿，哥，快来看看这批货合不合心意！我刚从后街仓库直接提出来的，连封条都是我亲手贴的，放这儿啦！", "Hey, bro, come and see if this lot suits you! Straight from the back street warehouse, and I put the seal on myself. I'm leaving it here!"),
            L("嘿，哥，专程给你跑一趟！你的货我爸非让我亲手交到你柜台上不可！", "Hey, bro, I made a special trip for you! My dad insisted I hand your goods over at your counter myself!"),
        };

        internal static readonly Line[] AvaDeliveredElsewhere =
        {
            null,
            L("喂，开门收货啊。你前柜台摆得满满当当的，箱子我塞到 {0} 去了。", "Hey, open up for your delivery. Your front counter is crammed full, so I stuck the box in {0}."),
            L("嘿，哥，你的件！看你前柜台堆满了家伙，我干脆帮你把箱子搬到 {0} 了，省得挡你做生意！", "Hey, bro, your package! Your front counter is full of hardware, so I just moved the box to {0} for you. Wouldn't want it in the way of business!"),
            L("嘿，哥，送货上门！你这柜台比我家库房还挤，包裹我熟门熟路给你搁 {0} 里了，记得去拆啊！", "Hey, bro, delivery! Your counter is more crowded than our storeroom, so I put the package in {0}; I know my way around. Don't forget to open it!"),
            L("嘿，哥，专程给你跑一趟！前头没空地儿，我帮你放进 {0} 了！", "Hey, bro, I made a special trip for you! There was no room up front, so I put it in {0} for you!"),
        };

        internal static readonly Line[] AvaNoRoom =
        {
            null,
            L("喂，你这店里塞得连个放箱子的缝儿都没了。快腾块地方出来，我赶时间呢。", "Hey, there isn't even a gap for a box in this place. Clear a spot quick, I'm in a hurry."),
            L("嘿，哥，你这店里塞得也太满了吧！快腾个空位出来，箱子沉着呢。", "Hey, bro, your shop is way too full! Make some room quick, this box is heavy."),
            L("嘿，哥，生意这么火，满屋子连落箱子的地儿都没啦！快挪一小块空位给我。", "Hey, bro, business is booming, there's nowhere left to set a box down! Free up a little space for me."),
            L("嘿，哥，你这铺子都快堆成军火库啦！快帮我腾个地方，我把箱子给你放好。", "Hey, bro, your place is turning into an armory! Make room for me and I'll set the box down properly."),
        };

        internal static readonly Line[] AvaDeliveryBye =
        {
            null,
            L("货交清了，我先走了啊。", "Everything's delivered. I'm off."),
            L("那我先撤啦，哥，忙你的！", "I'll get going then, bro. Back to work with you!"),
            L("走啦哥，夜里得空来后街铺子转转啊！", "Off I go, bro. Drop by the back street shop some night!"),
            L("回见啦哥，有事随时打专线喊我！", "See you, bro! Call me on the line anytime!"),
        };

        // Section 4: the shop at night with Yuri. The two lines of the first visit at a level, each said once (4-1).
        internal static readonly Line[][] YuriLevelVisit =
        {
            new[]
            {
                L("找到地方了？守时的人在这行活得长。", "Found the place? People who keep time live long in this trade."),
                L("架子上全是现货。看中哪件直接拿到台面上结账，不讲价。", "Everything on the shelves is in stock. Take what you want to the counter and pay. No haggling."),
            },
            new[]
            {
                L("这阵子看你出货挺稳，是个正经做买卖的。", "You've been moving goods steadily. You run an honest business."),
                L("二档货和一批实用改件给你挂出来了。白天急用单件，打 3955 找我。", "I've put out Restricted II goods and a batch of practical parts for you. If you need a single piece urgently in the daytime, call me at 3955."),
            },
            new[]
            {
                L("外头不少佣兵都在提你的铺子。你卖出去的枪越多，咱们这行的路子就越宽。", "Plenty of mercenaries out there talk about your shop. The more guns you sell, the wider the road for our trade."),
                L("从今晚起，军规货和极佳成色的家伙向你开放，账面给你让五分利。", "From tonight, military-grade goods and guns in excellent condition are open to you, and I'll take five percent off your bill."),
            },
            new[]
            {
                L("老主顾了。站里能把枪械买卖做到这个份上的人不多。", "You're a regular now. Not many on this station run a gun trade the way you do."),
                L("原厂未拆封的新枪和高阶瞄具都给你摆出来了，以后按九二折算。", "Factory-sealed new guns and high-end sights are out for you. From now on it's eight percent off."),
            },
            new[]
            {
                L("到今天，林肯军火行对你没有任何保留了，老搭档。", "As of today, Lincoln Arms holds nothing back from you, partner."),
                L("全店九折。外头严查的重武器和稀罕孤品，只要进了我的库房，头一个挑的人就是你。", "Ten percent off everything. The heavy weapons they hunt for outside and the one-of-a-kind pieces: once they're in my storeroom, you get first pick."),
            },
        };


        private static readonly System.Random random = new System.Random();

        internal static string Chat(bool ava, int level, string trigger, string action = null)
        {
            string speaker = ava ? "ava" : "yuri";
            var matches = new List<string>();
            foreach (var line in G009Data.StoreChatterEntries)
            {
                if ((line.Speaker == "eva" ? "ava" : line.Speaker) != speaker || line.Trigger != trigger ||
                    level < line.MinLevel || level > line.MaxLevel || action != null && action != line.Event) continue;
                matches.Add(line.Key);
            }
            if (matches.Count != 0) return G009Texts.Chatter(matches[random.Next(matches.Count)]);
            if (trigger == "counter" && action == "rare") return Chat(ava, level, trigger, "gun");
            return G009Texts.Chatter(speaker + ".enter." + level + ".0");
        }

        internal static string Date(int day)
        {
            return string.Format(Label("Day {0}", "День {0}", "Jour {0}", "Día {0}", "{0}日目", "第 {0} 天"), day);
        }

        internal static string Insufficient()
        {
            return Label("Insufficient credits", "Не хватает кредитов", "Crédits insuffisants",
                "Créditos insuficientes", "クレジット不足", "信用点不足");
        }

        internal static string Restock()
        {
            return string.Format(G009Texts.Extra("wild_restock_days"), LincolnGoods.DaysUntilRestock());
        }

        internal static string Quota()
        {
            return string.Format(G009Texts.Extra("wild_phone_quota"), LincolnPhone.LeftThisWeek(), Lincoln.WeeklyPhoneItems());
        }

        internal static string Status()
        {
            return ReputationScrollUI.Tier(Lincoln.Level()) + " · " + Lincoln.PointsText() + " · " +
                G009Texts.UI("header_discount") + " " + Lincoln.Discount() + "%";
        }

        // Section 7: the retired gunsmith, his number and the blind boxes on 4867.
        internal static readonly Line RetiredNumber = L("对了，我退下来以前攒了不少改件、旧枪和修枪零碎，搁家里也是落灰。我的号码是 4867，你要是缺东西使，打电话给我，老头子按箱打包卖给你。",
            "By the way, before I retired I piled up plenty of parts, old guns and repair odds and ends, and they're just gathering dust at home. My number is 4867. If you're short of something, give me a call and the old man will sell it to you by the box.");
        internal static readonly Line RetiredOpen = L("又怎么了，小子？", "What is it now, kid?");
        internal static readonly Line RetiredOpenWeekDone = L("又怎么了，小子？这周已经给你翻了三箱了，我这把老骨头折腾不动，下周再打来吧。",
            "What is it now, kid? I've already dug out three boxes for you this week. These old bones can't take any more. Call next week.");
        internal static readonly Line RetiredWeekDoneReply = L("行，您歇着，下周再说。", "Alright, take it easy. Next week, then.");
        internal static readonly Line RetiredHangUpShort = L("挂了。", "Hanging up.");
        internal static readonly Line RetiredAskSpare = L("你这里还有没有不用的东西。", "Got anything you're not using?");
        internal static readonly Line RetiredSpareReply = L("翻翻倒是有不少压箱底的旧货。你想淘换配件，还是整把的家伙？",
            "I could dig up plenty of old stuff from the bottom of my boxes. Are you after parts, or whole guns?");
        internal static readonly Line RetiredParts = L("配件。", "Parts.");
        internal static readonly Line RetiredPartsQuote = L("抽屉里还有一堆杂七杂八的改件，好坏都有，四个一箱打包 {0} 信用点卖给你，要吗？",
            "There's a drawer full of odds and ends, good and bad. Four to a box, {0} credits for the lot. Want it?");
        internal static readonly Line RetiredPartsYes = L("要了，钱给你打过去。", "I'll take it. Sending the money now.");
        internal static readonly Line RetiredPartsDone = L("行，给你封好箱，两天后捎过去。", "Fine. I'll seal a box and bring it over in two days.");
        internal static readonly Line RetiredPartsNoMoney = L("你小子兜里钱都不够，凑齐了再打来。", "You don't even have the money, kid. Call back when you do.");
        internal static readonly Line RetiredPartsNo = L("算了，我再想想。", "Never mind, let me think about it.");
        internal static readonly Line RetiredPartsNoReply = L("磨磨蹭蹭的。还有别的事吗？", "Dawdling, as always. Anything else?");
        internal static readonly Line RetiredGuns = L("枪械。", "Guns.");
        internal static readonly Line RetiredGunsNoPermit = L("你小子连张武器许可证都没办下来，整枪我可不敢塞给你，先去把证办了再来。",
            "You haven't even got a weapon permit, kid. I won't slip you a whole gun. Go and get your permit first.");
        internal static readonly Line RetiredGunsNoPermitBack = L("好吧，那看看别的。", "Alright, something else then.");
        internal static readonly Line RetiredGunsAsk = L("按你现在的证，我柜子里能匀给你的旧枪有这几类，具体摸到哪把、什么成色全看运气，挑一类吧。",
            "With the permit you have, these are the kinds of old guns I can spare from my cabinet. Which one you get and in what condition is down to luck. Pick a kind.");
        internal static readonly Line RetiredGunsChoice = L("{0}盲盒，{1} 信用点。", "{0} blind box, {1} credits.");
        internal static readonly Line RetiredGunsMore = L("还有别的类别吗？", "Any other kinds?");
        internal static readonly Line RetiredGunsNo = L("先不买枪了。", "No guns for now.");
        internal static readonly Line RetiredGunsDone = L("行，给你从{0}堆里摸一把装箱，两天后送到。", "Fine. I'll fish one out of the {0} pile and box it. It'll be there in two days.");
        internal static readonly Line RetiredGunsNoMoney = L("账上钱不够啊小子，攒够了再来淘换。", "Not enough money, kid. Save up and come back.");
        internal static readonly Line RetiredBack = L("我再看看别的。", "Let me look at something else.");
        internal static readonly Line RetiredAskMaterials = L("我修枪缺点材料。", "I'm short of repair materials.");
        internal static readonly Line RetiredMaterialsQuote = L("工作台底下还剩些螺丝、零件、酒精和擦枪料，六个一箱打包 {0} 信用点，给你匀一箱？",
            "There are still some screws, parts, alcohol and cleaning stuff under the workbench. Six to a box, {0} credits. Want one?");
        internal static readonly Line RetiredMaterialsYes = L("行，给我来一箱。", "Sure, one box.");
        internal static readonly Line RetiredMaterialsDone = L("收到了，装好箱两天后给你送过去。", "Got it. I'll pack the box and send it over in two days.");
        internal static readonly Line RetiredMaterialsNoMoney = L("这么点材料钱都差？先去挣两单再说吧。", "You can't even cover a few materials? Go and earn some first.");
        internal static readonly Line RetiredMaterialsNo = L("先不用了。", "Not now.");
        internal static readonly Line RetiredMaterialsNoReply = L("那还有别的事吗？", "Anything else, then?");
        internal static readonly Line RetiredBye = L("没事了，回头再聊。", "Nothing else. Talk later.");
        internal static readonly Line RetiredHangUp = L("少惹麻烦，挂了。", "Stay out of trouble. Hanging up.");

        // 7-2: the courier who brings the boxes.
        internal static readonly Line BoxDelivered = L("你在电话里跟老爷子淘换的箱子，给你送来了，自己拆封吧。",
            "Here's the box you got from the old man on the phone. Open it yourself.");
        internal static readonly Line BoxDeliveredElsewhere = L("你在电话里跟老爷子淘换的箱子送到了。前柜台没空位，给你放到 {0} 了。",
            "The box you got from the old man on the phone is here. There was no room on the front counter, so it's in {0}.");
        internal static readonly Line BoxNoRoom = L("箱子到了，可你店里哪儿都塞不下。你腾个地方，我等着。",
            "The box is here, but there's nowhere to put it in your shop. Clear a space; I'll wait.");
        internal static readonly Line BoxBye = L("回头见。", "See you.");
    }
}
