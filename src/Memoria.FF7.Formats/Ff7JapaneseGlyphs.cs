// The Japanese byte-to-Unicode mappings below are from ff7tools.
// Copyright (C) Christian Bauer <www.cebix.net>
// Permission to use, copy, modify, and/or distribute this software for any
// purpose with or without fee is hereby granted, provided that the above
// copyright notice and this permission notice appear in all copies.

namespace Memoria.FF7.Formats;

internal static class Ff7JapaneseGlyphs
{
    private static readonly string[] Banks =
    [
        "バばビびブぶベべボぼガがギぎグぐゲげゴごザざジじズずゼぜゾぞ" +
        "ダだヂぢヅづデでドどヴパぱピぴプぷペぺポぽ012345678" +
        "9、。 ハはヒひフふヘへホほカかキきクくケけコこサさシしスす" +
        "セせソそタたチちツつテてトとウうアあイいエえオおナなニにヌぬ" +
        "ネねノのマまミみムむメめモもラらリりルるレれロろヤやユゆヨよ" +
        "ワわンんヲをッっャゃュゅョょァぁィぃゥぅェぇォぉ!?『』．+" +
        "ABCDEFGHIJKLMNOPQRSTUVWXYZ・*ー〜" +
        "…%/:&【】♥→αβ「」()-=   ⑬",
        "必殺技地獄火炎裁雷大怒斬鉄剣槍海衝聖審判転生改暗黒釜天崩壊零" +
        "式自爆使放射臭息死宣告凶破晄撃画龍晴点睛超究武神覇癒風邪気封" +
        "印吹烙星守護命鼓動福音掌打水面蹴乱闘合体疾迅明鏡止抜山蓋世血" +
        "祭鎧袖一触者滅森羅万象装備器攻魔法召喚獣呼出持相手物確率弱投" +
        "付与変化片方行決定分直前真似覚列後位置防御発回連続敵全即効果" +
        "尾毒消金針乙女興奮剤鎮静能薬英雄榴弾右腕砂時計糸戦惑草牙南極" +
        "冷結晶電鳥角有害質爪光月反巨目砲重力球空双野菜実兵単毛茶色髪",
        "安香花会員蜂蜜館下着入先不子供屋商品景交換階模型部離場所仲間" +
        "無制限殿様秘氷河図何材料雪上進事古代種鍵娘紙町住奥眠楽最初村" +
        "雨釘陸吉揮叢雲軍異常通威父蛇矛青偃刀戟十字裏車円輪卍折鶴倶戴" +
        "螺貝突銀玉正宗具甲烈属性吸収半減土高級状態縁闇睡石徐々的指混" +
        "呪開始歩復盗小治理同速遅逃去視複味沈黙還倍数瀕取返人今差誰当" +
        "拡散飛以外暴避振身中旋津波育機械擲炉新両本君洞内作警特殊板強" +
        "穴隊族亡霊鎖足刃頭怪奇虫跳侍左首潜長親衛塔宝条像忍謎般見報充" +
        "填完了銃元経験値終獲得名悲蛙操成費背切替割",
        "由閉記憶選番街底忘都過艇路運搬船基心港末宿西道艦家乗竜巻迷宮" +
        "絶壁支社久件想秒予多落受組余系標起迫日勝形引現解除磁互口廃棄" +
        "汚染液活令副隠主斉登温泉百段熱走急降奪響嵐移危戻遠吠軟骨言葉" +
        "震叫噴舞狩粉失敗眼激盤逆鱗踏喰盾叩食凍退木吐線魅押潰曲翼教皇" +
        "太陽界案挑援赤往殴意東北参知聞来仕別集信用思毎悪枯考然張好伍" +
        "早各独配腐話帰永救感故売浮市加流約宇礼束母男年待宙立残俺少精" +
        "士私険関倒休我許郷助要問係旧固荒稼良議導夢追説声任柱満未顔旅",
        "友伝夜探対調民読占頼若学識業歳争苦織困答準恐認客務居他再幸役" +
        "縮情豊夫近窟責建求迎貸期工算湿難保帯届凝笑向可遊襲申次国素題" +
        "普密望官泣創術演輝買途浴老幼利門格原管牧炭彼房驚禁注整衆語証" +
        "深層査渡号科欲店括坑酬緊研権書暇兄派造広川賛駅絡在党岸服捜姉" +
        "敷胸刑谷痛岩至勢畑姿統略抹展示修酸製歓接障災室索扉傷録優基讐" +
        "勇司境璧医怖狙協犯資設雇根億脱富躍純写病依到練順園総念維検朽" +
        "圧補公働因朝浪祝恋郎勉春功耳恵緑美辺昇悩泊低酒影競二矢瞬希志",
        "孫継団給抗違提断島栄油就僕存企比浸非応細承編排努締談趣埋営文" +
        "夏個益損額区寒簡遣例肉博幻量昔臓負討悔膨飲妄越憎増枚皆愚療庫" +
        "涙照冗壇坂訳抱薄義騒奴丈捕被概招劣較析繁殖耐論貴称千歴史募容" +
        "噂壱胞鳴表雑職妹氏踊停罪甘健焼払侵頃愛便田舎孤晩清際領評課勤" +
        "謝才偉誤価欠寄忙従五送周頑労植施販台度嫌諸習緒誘仮借輩席戒弟" +
        "珍酔試騎霜鉱裕票券専祖惰偶怠罰熟牲燃犠快劇拠厄抵適程繰腹橋白" +
        "処匹杯暑坊週秀看軽棊和平王姫庭観航横帳丘亭財律布規謀積刻陥類",
    ];

    internal static bool IsAssigned(int bank, byte code) => code < Banks[bank].Length;

    public static char Decode(int bank, byte code)
    {
        string glyphs = Banks[bank];
        return code < glyphs.Length ? glyphs[code] : throw new InvalidDataException($"Unsupported FFVII Japanese glyph in bank {bank} at index {code:X2}.");
    }

    public static bool TryEncode(char character, out int bank, out byte code)
    {
        for (bank = 0; bank < Banks.Length; bank++)
        {
            int index = Banks[bank].IndexOf(character);
            if (index >= 0)
            {
                code = (byte)index;
                return true;
            }
        }
        code = 0;
        return false;
    }
}
