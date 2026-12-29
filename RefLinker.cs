using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;

namespace MySwordViewer;

/// <summary>
/// Auto-detects Bible verse references in module text and turns them into
/// clickable links (a.rx / data-ref), and parses reference strings back into
/// book/chapter/verse for navigation. Supports the numeric MySword form
/// (43.3.16), text forms (John 3:16, 요 3:16, 创世记 1:1, 1Joh 3:16 …) in
/// many languages, plus 장/절 and 章/節 notations.
/// </summary>
public static class RefLinker
{
    // ---------------- Book alias table ----------------

    private static readonly Dictionary<string, int> Aliases = new(StringComparer.OrdinalIgnoreCase);

    private static void A(int book, params string[] aliases)
    {
        foreach (var a in aliases)
            if (a.Length > 0 && !Aliases.ContainsKey(a)) Aliases[a] = book;
    }

    private static bool _aliasesInit;
    private static void InitAliases()
    {
        if (_aliasesInit) return;
        _aliasesInit = true;
        // ---- English (full names + common abbreviations) ----
        A(1, "Genesis", "Gen", "Ge", "Gn");
        A(2, "Exodus", "Exod", "Exo", "Ex");
        A(3, "Leviticus", "Lev", "Lv", "Le");
        A(4, "Numbers", "Num", "Nm", "Numb", "Nu");
        A(5, "Deuteronomy", "Deut", "Deu", "Dt", "De");
        A(6, "Joshua", "Josh", "Jos", "Jsh");
        A(7, "Judges", "Judg", "Jdg", "Jgs", "Jud");
        A(8, "Ruth", "Rut", "Ru");
        A(9, "1 Samuel", "1Sam", "1Sm", "1Sa");
        A(10, "2 Samuel", "2Sam", "2Sm", "2Sa");
        A(11, "1 Kings", "1Kgs", "1Ki", "1Kg", "1 Kings.");
        A(12, "2 Kings", "2Kgs", "2Ki", "2Kg");
        A(13, "1 Chronicles", "1Chr", "1Ch", "1 Chr", "1Chron");
        A(14, "2 Chronicles", "2Chr", "2Ch", "2 Chr", "2Chron");
        A(15, "Ezra", "Ezr", "Esdras");
        A(16, "Nehemiah", "Neh", "Ne");
        A(17, "Esther", "Esth", "Est", "Et");
        A(18, "Job", "Jb");
        A(19, "Psalms", "Psalm", "Psa", "Ps", "Pss", "Ps.");
        A(20, "Proverbs", "Prov", "Pr", "Proverbs.");
        A(21, "Ecclesiastes", "Eccl", "Ecc", "Qoheleth");
        A(22, "Song of Solomon", "Song of Songs", "Canticles", "Song", "Sos", "Sng", "Ct", "Canticum");
        A(23, "Isaiah", "Isa", "Is", "Is.");
        A(24, "Jeremiah", "Jer", "Jr", "Jer.");
        A(25, "Lamentations", "Lam", "Lm", "La");
        A(26, "Ezekiel", "Ezek", "Ezk", "Ez");
        A(27, "Daniel", "Dan", "Dn", "Da");
        A(28, "Hosea", "Hos", "Ho");
        A(29, "Joel", "Jl", "Joe");
        A(30, "Amos", "Am");
        A(31, "Obadiah", "Obad", "Ob", "Obd");
        A(32, "Jonah", "Jonah", "Jnh", "Jon");
        A(33, "Micah", "Mic", "Mi");
        A(34, "Nahum", "Nah", "Na");
        A(35, "Habakkuk", "Hab", "Hb");
        A(36, "Zephaniah", "Zeph", "Zep", "Zp");
        A(37, "Haggai", "Hag", "Hg");
        A(38, "Zechariah", "Zech", "Zec", "Zch", "Zech.");
        A(39, "Malachi", "Mal", "Ml");
        A(40, "Matthew", "Matt", "Matthew", "Mt", "Mt.");
        A(41, "Mark", "Mark", "Mk", "Mk.", "Mrk", "Mr");
        A(42, "Luke", "Luke", "Lk", "Lk.", "Lu");
        A(43, "John", "John", "Jn", "Jhn", "Joh");
        A(44, "Acts", "Acts", "Act", "Ac");
        A(45, "Romans", "Rom", "Rm", "Ro");
        A(46, "1 Corinthians", "1Cor", "1Co", "1Cor.");
        A(47, "2 Corinthians", "2Cor", "2Co");
        A(48, "Galatians", "Gal", "Ga");
        A(49, "Ephesians", "Eph", "Ep");
        A(50, "Philippians", "Phil", "Php", "Pp", "Phil.");
        A(51, "Colossians", "Col", "Ko");
        A(52, "1 Thessalonians", "1Thess", "1Th", "1Thess.");
        A(53, "2 Thessalonians", "2Thess", "2Th");
        A(54, "1 Timothy", "1Tim", "1Ti", "1Tm");
        A(55, "2 Timothy", "2Tim", "2Ti", "2Tm");
        A(56, "Titus", "Titus", "Tit", "Tit.");
        A(57, "Philemon", "Phlm", "Phm", "Philem", "Philem.");
        A(58, "Hebrews", "Heb", "He");
        A(59, "James", "James", "Jas", "Jm");
        A(60, "1 Peter", "1Peter", "1Pet", "1Pe", "1Pt", "1Ptr");
        A(61, "2 Peter", "2Peter", "2Pet", "2Pe", "2Pt", "2Ptr");
        A(62, "1 John", "1John", "1Jn", "1Jo", "1Jhn");
        A(63, "2 John", "2John", "2Jn", "2Jo", "2Jhn");
        A(64, "3 John", "3John", "3Jn", "3Jo", "3Jhn");
        A(65, "Jude", "Jude", "Jud");
        A(66, "Revelation", "Revelation", "Rev", "Re", "Rv", "Apocalypse", "Apoc");

        // ---- Korean ----
        A(1, "창세기", "창세기서", "창");
        A(2, "출애굽기", "출애굽기서", "출");
        A(3, "레위기", "레위기서", "레");
        A(4, "민수기", "민수기서", "민");
        A(5, "신명기", "신명기서", "신");
        A(6, "여호수아기", "여호수아", "수");
        A(7, "사사기", "사사기서", "판", "삿");
        A(8, "룻기", "룻기서", "룻");
        A(9, "사무엘상", "사무엘상서", "삼상");
        A(10, "사무엘하", "사무엘하서", "삼하");
        A(11, "열왕기상", "열왕기상서", "왕상");
        A(12, "열왕기하", "열왕기하서", "왕하");
        A(13, "역대상", "역대상서", "대상");
        A(14, "역대하", "역대하서", "대하");
        A(15, "에스라기", "에스라", "스라", "스");
        A(16, "느헤미야기", "느헤미야", "느");
        A(17, "에스더기", "에스더", "에");
        A(18, "욥기", "욥기서", "욥");
        A(19, "시편", "시편서", "시");
        A(20, "잠언", "잠언서", "잠");
        A(21, "전도서", "전도서서", "전");
        A(22, "솔로몬의노래", "아가", "아가서", "송");
        A(23, "이사야서", "이사야", "사");
        A(24, "예레미야서", "예레미야", "렘");
        A(25, "예레미야애가", "애가", "애가서", "애");
        A(26, "에스겔서", "에스겔", "겔");
        A(27, "다니엘서", "다니엘", "단");
        A(28, "호세아서", "호세아", "호");
        A(29, "요엘서", "요엘", "엘");
        A(30, "아모스서", "아모스", "암");
        A(31, "오바댜서", "오바댜", "옵");
        A(32, "요나서", "요나", "욘");
        A(33, "미가서", "미가", "미");
        A(34, "나훔서", "나훔", "나");
        A(35, "하박국서", "하박국", "합");
        A(36, "스바냐서", "스바냐", "습");
        A(37, "학개서", "학개", "학");
        A(38, "스가랴서", "스가랴", "슥");
        A(39, "말라기서", "말라기", "말");
        A(40, "마태복음", "마태복음서", "마태", "마");
        A(41, "마가복음", "마가복음서", "마가", "막");
        A(42, "누가복음", "누가복음서", "누가", "눅");
        A(43, "요한복음", "요한복음서", "요한복음", "요한", "요");
        A(44, "사도행전", "사도행전서", "행전", "행");
        A(45, "로마서", "로마", "롬");
        A(46, "고린도전서", "고린도전서서", "고전");
        A(47, "고린도후서", "고린도후서서", "고후");
        A(48, "갈라디아서", "갈라디아", "갈");
        A(49, "에베소서", "에베소", "엡");
        A(50, "빌립보서", "빌립보", "빌");
        A(51, "골로새서", "골로새", "골");
        A(52, "데살로니가전서", "데살로니가전서서", "살전");
        A(53, "데살로니가후서", "데살로니가후서서", "살후");
        A(54, "디모데전서", "디모데전서서", "딤전");
        A(55, "디모데후서", "디모데후서서", "딤후");
        A(56, "디도서", "디도", "딛");
        A(57, "빌레몬서", "빌레몬", "몬");
        A(58, "히브리서", "히브리", "히");
        A(59, "야고보서", "야고보", "약");
        A(60, "베드로전서", "베드로전서서", "벧전");
        A(61, "베드로후서", "베드로후서서", "벧후");
        A(62, "요한일서", "요한일서서", "요일");
        A(63, "요한이서", "요한이서서", "요이");
        A(64, "요한삼서", "요한삼서서", "요삼");
        A(65, "유다서", "유다", "유");
        A(66, "요한계시록", "요한계시록서", "계시록", "계");

        // ---- Japanese ----
        A(1, "創世記");
        A(2, "出エジプト記", "出エジプト");
        A(3, "レビ記");
        A(4, "民数記");
        A(5, "申命記");
        A(6, "ヨシュア記", "ヨシュア");
        A(7, "士師記", "士師");
        A(8, "ルツ記", "ルツ");
        A(9, "サムエル記上", "サムエル記上", "サムエル上", "サムエル記", "サムエル");
        A(10, "サムエル記下", "サムエル記下", "サムエル下");
        A(11, "列王記上", "列王記上", "列王記", "列王");
        A(12, "列王記下", "列王記下");
        A(13, "歴代誌上", "歴代誌上", "歴代誌", "歴代");
        A(14, "歴代誌下", "歴代誌下");
        A(15, "エズラ記", "エズラ");
        A(16, "ネヘミヤ記", "ネヘミヤ");
        A(17, "エステル記", "エステル");
        A(18, "ヨブ記", "ヨブ");
        A(19, "詩篇", "詩篇");
        A(20, "箴言", "箴言");
        A(21, "伝道者の書", "伝道者");
        A(22, "雅歌", "雅歌");
        A(23, "イザヤ書", "イザヤ");
        A(24, "エレミヤ書", "エレミヤ");
        A(25, "哀歌", "哀歌");
        A(26, "エゼキエル書", "エゼキエル");
        A(27, "ダニエル書", "ダニエル");
        A(28, "ホセア書", "ホセア");
        A(29, "ヨエル書", "ヨエル");
        A(30, "アモス書", "アモス");
        A(31, "オバデヤ書", "オバデヤ");
        A(32, "ヨナ書", "ヨナ");
        A(33, "ミカ書", "ミカ");
        A(34, "ナホム書", "ナホム");
        A(35, "ハバクク書", "ハバクク");
        A(36, "ゼパニヤ書", "ゼパニヤ");
        A(37, "ハガイ書", "ハガイ");
        A(38, "ゼカリヤ書", "ゼカリヤ");
        A(39, "マラキ書", "マラキ");
        A(40, "マタイによる福音書", "マタイ福音書", "マタイの福音書", "マタイ", "マタイ福音");
        A(41, "マルコによる福音書", "マルコ福音書", "マルコの福音書", "マルコ", "マルコ福音");
        A(42, "ルカによる福音書", "ルカ福音書", "ルカの福音書", "ルカ", "ルカ福音");
        A(43, "ヨハネによる福音書", "ヨハネ福音書", "ヨハネの福音書", "ヨハネ", "ヨハネ福音");
        A(44, "使徒行伝", "使徒行伝書", "使徒行");
        A(45, "ローマ人への手紙", "ローマ人の手紙", "ローマ人への手紙", "ローマ人", "ローマ書", "ローマ");
        A(46, "コリント人への手紙第一", "コリント人への手紙一", "コリント人への手紙", "コリント人", "コリント第一", "コリント人の手紙");
        A(47, "コリント人への手紙第二", "コリント人への手紙二", "コリント第二");
        A(48, "ガラテヤ人への手紙", "ガラテヤ人の手紙", "ガラテヤ人", "ガラテヤ", "ガラテヤ書");
        A(49, "エペソ人への手紙", "エペソ人の手紙", "エペソ人", "エペソ", "エペソ書");
        A(50, "ピリピ人への手紙", "ピリピ人の手紙", "ピリピ人", "ピリピ", "ピリピ書");
        A(51, "コロサイ人への手紙", "コロサイ人の手紙", "コロサイ人", "コロサイ", "コロサイ書");
        A(52, "テサロニケ人への手紙第一", "テサロニケ人への手紙一", "テサロニケ人", "テサロニケ第一", "テサロニケ");
        A(53, "テサロニケ人への手紙第二", "テサロニケ人への手紙二", "テサロニケ第二");
        A(54, "テモテへの手紙第一", "テモテへの手紙一", "テモテ人への手紙", "テモテ第一", "テモテ");
        A(55, "テモテへの手紙第二", "テモテへの手紙二", "テモテ第二");
        A(56, "テトスへの手紙", "テトスの手紙", "テトス");
        A(57, "ピレモンへの手紙", "ピレモンの手紙", "ピレモン");
        A(58, "ヘブル人への手紙", "ヘブル人の手紙", "ヘブル人", "ヘブル", "ヘブライ");
        A(59, "ヤコブの手紙", "ヤコブの手紙", "ヤコブ");
        A(60, "ペテロの手紙第一", "ペテロの手紙一", "ペテロの手紙", "ペテロ第一", "ペテロ");
        A(61, "ペテロの手紙第二", "ペテロの手紙二", "ペテロ第二");
        A(62, "ヨハネの手紙第一", "ヨハネの手紙一", "ヨハネの手紙", "ヨハネ第一");
        A(63, "ヨハネの手紙第二", "ヨハネの手紙二", "ヨハネ第二");
        A(64, "ヨハネの手紙第三", "ヨハネの手紙三", "ヨハネ第三");
        A(65, "ユダの手紙", "ユダの手紙", "ユダ");
        A(66, "ヨハネの黙示録", "黙示録", "ヨハネ黙示録", "黙示");

        // ---- Chinese (simplified + traditional full names) ----
        A(1, "创世记", "創世記", "创", "創");
        A(2, "出埃及记", "出埃及記", "出");
        A(3, "利未记", "利未記", "利");
        A(4, "民数记", "民數記", "民");
        A(5, "申命记", "申命記", "申");
        A(6, "约书亚记", "約書亞記", "书亚", "書亞");
        A(7, "士师记", "士師記", "士师", "士師");
        A(8, "路得记", "路得記", "路得");
        A(9, "撒母耳记上", "撒母耳記上", "撒上", "撒母耳上");
        A(10, "撒母耳记下", "撒母耳記下", "撒下", "撒母耳下");
        A(11, "列王纪上", "列王紀上", "王上", "列王上");
        A(12, "列王纪下", "列王紀下", "王下", "列王下");
        A(13, "历代志上", "歷代誌上", "代上", "历代上", "歷代上");
        A(14, "历代志下", "歷代誌下", "代下", "历代下", "歷代下");
        A(15, "以斯拉记", "以斯拉記", "拉斯");
        A(16, "尼希米记", "尼希米記", "尼希");
        A(17, "以斯帖记", "以斯帖記", "斯帖");
        A(18, "约伯记", "約伯記", "约伯", "約伯");
        A(19, "诗篇", "詩篇", "诗篇");
        A(20, "箴言", "箴言");
        A(21, "传道书", "傳道書", "传道", "傳道");
        A(22, "雅歌", "雅歌", "雅歌");
        A(23, "以赛亚书", "以賽亞書", "赛亚", "賽亞", "以赛", "以賽");
        A(24, "耶利米书", "耶利米書", "耶利米");
        A(25, "耶利米哀歌", "耶利米哀歌", "哀歌");
        A(26, "以西结书", "以西結書", "西结", "西結");
        A(27, "但以理书", "但以理書", "但以理");
        A(28, "何西阿书", "何西阿書", "何西阿");
        A(29, "约珥书", "約珥書", "珥");
        A(30, "阿摩司书", "阿摩司書", "阿摩司");
        A(31, "俄巴底亚书", "俄巴底亞書", "俄巴底亚", "俄巴底亞");
        A(32, "约拿书", "約拿書", "约拿", "約拿");
        A(33, "弥迦书", "彌迦書", "弥迦", "彌迦");
        A(34, "那鸿书", "那鴻書", "那鸿", "那鴻");
        A(35, "哈巴谷书", "哈巴谷書", "哈巴谷");
        A(36, "西番雅书", "西番雅書", "西番雅");
        A(37, "哈该书", "哈該書", "哈该", "哈該");
        A(38, "撒迦利亚书", "撒迦利亞書", "撒迦利亚", "撒迦利亞");
        A(39, "玛拉基书", "瑪拉基書", "玛拉基", "瑪拉基");
        A(40, "马太福音", "馬太福音", "马太", "馬太", "太");
        A(41, "马可福音", "馬可福音", "马可", "馬可", "可");
        A(42, "路加福音", "路加福音", "路加", "路");
        A(43, "约翰福音", "約翰福音", "约翰", "約翰", "约", "約");
        A(44, "使徒行传", "使徒行傳", "使徒行", "徒");
        A(45, "罗马书", "羅馬書", "罗马", "羅馬", "罗", "羅");
        A(46, "哥林多前书", "哥林多前書", "林前");
        A(47, "哥林多后书", "哥林多後書", "林后");
        A(48, "加拉太书", "加拉太書", "加拉太", "加");
        A(49, "以弗所书", "以弗所書", "以弗所", "弗");
        A(50, "腓立比书", "腓立比書", "腓立比", "腓");
        A(51, "歌罗西书", "歌羅西書", "歌罗西", "歌羅西", "西");
        A(52, "帖撒罗尼迦前书", "帖撒羅尼迦前書", "帖前");
        A(53, "帖撒罗尼迦后书", "帖撒羅尼迦後書", "帖后");
        A(54, "提摩太前书", "提摩太前書", "提前");
        A(55, "提摩太后书", "提摩太後書", "提后");
        A(56, "提多书", "提多書", "提多");
        A(57, "腓利门书", "腓利門書", "腓门", "腓門", "门", "門");
        A(58, "希伯来书", "希伯來書", "希伯来", "希伯來", "希", "來");
        A(59, "雅各书", "雅各書", "雅各", "雅");
        A(60, "彼得前书", "彼得前書", "彼得前", "彼前");
        A(61, "彼得后书", "彼得後書", "彼得后", "彼得後", "彼后");
        A(62, "约翰一书", "約翰一書", "约一", "約一", "约翰一", "約翰一");
        A(63, "约翰二书", "約翰二書", "约二", "約二", "约翰二", "約翰二");
        A(64, "约翰三书", "約翰三書", "约三", "約三", "约翰三", "約翰三");
        A(65, "犹大书", "猶大書", "犹大", "猶大", "犹", "猶");
        A(66, "启示录", "啟示錄", "启示", "啟示", "启", "啟");

        // ---- German ----
        A(1, "1. Mose", "1 Mose", "1Mose", "1Mo", "1.Mose", "1. Mos.", "1.Mos.", "1 Mos.");
        A(2, "2. Mose", "2 Mose", "2Mose", "2Mo", "2. Mos.", "2.Mos.", "2 Mos.");
        A(3, "3. Mose", "3 Mose", "3Mose", "3Mo", "3. Mos.", "3.Mos.", "3 Mos.");
        A(4, "4. Mose", "4 Mose", "4Mose", "4Mo", "4. Mos.", "4.Mos.", "4 Mos.");
        A(5, "5. Mose", "5 Mose", "5Mose", "5Mo", "5. Mos.", "5.Mos.", "5 Mos.");
        A(6, "Josua", "Jos.");
        A(7, "Richter", "Ri.");
        A(8, "Rut", "Rth.");
        A(9, "1. Samuel", "1 Samuel", "1Sam", "1.Samuel", "1. Sam.", "1 Sam.", "1.Sam.");
        A(10, "2. Samuel", "2 Samuel", "2Sam", "2.Samuel", "2. Sam.", "2 Sam.", "2.Sam.");
        A(11, "1. Könige", "1 Könige", "1Kön", "1.Könige", "1Koenige");
        A(12, "2. Könige", "2 Könige", "2Kön", "2.Könige");
        A(13, "1. Chronik", "1 Chronik", "1Chr", "1.Chronik");
        A(14, "2. Chronik", "2 Chronik", "2Chr", "2.Chronik");
        A(15, "Esra", "Esdras", "Esr.");
        A(16, "Nehemia", "Neh.");
        A(17, "Ester", "Esther", "Est.");
        A(18, "Hiob", "Hiob", "Hi.");
        A(19, "Psalmen", "Psalter", "Psalm", "Ps.", "Ps", "Pss");
        A(20, "Sprüche", "Sprüche Salomos", "Spr.", "Spr");
        A(21, "Prediger", "Pred.", "Pred");
        A(22, "Hohelied", "Hoheslied", "Hld.", "Hld");
        A(23, "Jesaja", "Jes.", "Jes");
        A(24, "Jeremia", "Jer.", "Jer", "Jerem.", "Jerem");
        A(25, "Klagelieder", "Klagelied", "Klgl.", "Klgl");
        A(26, "Hesekiel", "Hes.", "Hes");
        A(27, "Daniel", "Dan.", "Dan");
        A(28, "Hosea", "Hos.", "Hos");
        A(29, "Joel", "Jl.");
        A(30, "Amos", "Am.");
        A(31, "Obadja", "Obd.", "Obd");
        A(32, "Jona", "Jon.");
        A(33, "Micha", "Mi.", "Mi");
        A(34, "Nahum", "Na.", "Na");
        A(35, "Habakuk", "Hab.");
        A(36, "Zefanja", "Zef.", "Zef");
        A(37, "Haggai", "Hag.");
        A(38, "Sacharja", "Sach.", "Sach");
        A(39, "Maleachi", "Mal.", "Mal");
        A(40, "Matthäus", "Matthaeus", "Matt.", "Mt.", "Mt", "Matth.", "Matth");
        A(41, "Markus", "Mark.", "Mk.", "Mk");
        A(42, "Lukas", "Luk.", "Lk.", "Lk");
        A(43, "Johannes", "Joh.", "Joh", "Jh.");
        A(44, "Apostelgeschichte", "Apg.", "Apg", "Apostelgesch.", "Apostelg.", "Apostelgesch", "Apgsch.", "Apgsch", "Ap.");
        A(45, "Römer", "Röm.", "Röm", "Rm.", "Rm");
        A(46, "1. Korinther", "1 Korinther", "1Kor.", "1Kor", "1.Korinther", "1. Kor.", "1.Kor.", "1 Kor.", "1.Kor", "1. Kor");
        A(47, "2. Korinther", "2 Korinther", "2Kor.", "2Kor", "2.Korinther", "2. Kor.", "2.Kor.", "2 Kor.", "2.Kor", "2. Kor");
        A(48, "Galater", "Gal.", "Gal");
        A(49, "Epheser", "Eph.", "Eph");
        A(50, "Philipper", "Phil.", "Phil", "Pp.");
        A(51, "Kolosser", "Kol.", "Kol");
        A(52, "1. Thessalonicher", "1 Thessalonicher", "1Thess.", "1Thess", "1. Thess.", "1.Thess.", "1 Thess.", "1.Thessal.", "1. Thessal.", "1 Thessal.", "1.Thessal");
        A(53, "2. Thessalonicher", "2 Thessalonicher", "2Thess.", "2Thess", "2. Thess.", "2.Thess.", "2 Thess.", "2.Thessal.", "2. Thessal.", "2 Thessal.", "2.Thessal");
        A(54, "1. Timotheus", "1 Timotheus", "1Tim.", "1Tim", "1. Tim.", "1.Tim.", "1 Tim.", "1.Timoth.", "1. Timoth.", "1 Timoth.", "1.Timoth");
        A(55, "2. Timotheus", "2 Timotheus", "2Tim.", "2Tim", "2. Tim.", "2.Tim.", "2 Tim.", "2.Timoth.", "2. Timoth.", "2 Timoth.", "2.Timoth");
        A(56, "Titus", "Tit.", "Tit");
        A(57, "Philemon", "Phlm.", "Phlm", "Philem.");
        A(58, "Hebräer", "Hebr.", "Hebr", "Heb");
        A(59, "Jakobus", "Jak.", "Jak");
        A(60, "1. Petrus", "1 Petrus", "1Petr.", "1Petr", "1.Petrus", "1. Petri", "1 Petri", "1.Petri", "1Petri");
        A(61, "2. Petrus", "2 Petrus", "2Petr.", "2Petr", "2.Petrus", "2. Petri", "2 Petri", "2.Petri", "2Petri");
        A(62, "1. Johannes", "1 Johannes", "1Joh.", "1Joh", "1.Johannes", "1. Joh.", "1.Joh.", "1 Joh.", "1. Joh", "1.Joh", "1 Joh", "1.Joh.");
        A(63, "2. Johannes", "2 Johannes", "2Joh.", "2Joh", "2.Johannes", "2. Joh.", "2.Joh.", "2 Joh.", "2. Joh", "2.Joh", "2 Joh", "2.Joh.");
        A(64, "3. Johannes", "3 Johannes", "3Joh.", "3Joh", "3.Johannes", "3. Joh.", "3.Joh.", "3 Joh.", "3. Joh", "3.Joh", "3 Joh", "3.Joh.");
        A(65, "Judas", "Jud.", "Jud");
        A(66, "Offenbarung", "Offb.", "Offb", "Apk.", "Apk", "Offbg.", "Offenb.", "Off.");

        // ---- French ----
        A(1, "Genèse", "Genese", "Gen.", "Gen");
        A(2, "Exode", "Ex.", "Ex");
        A(3, "Lévitique", "Levitique", "Lév.", "Lev");
        A(4, "Nombres", "Nom.", "Nom");
        A(5, "Deutéronome", "Deuteronome", "Deut.", "Deu");
        A(6, "Josué", "Jos.", "Jos");
        A(7, "Juges", "Jg.", "Jg", "Jd");
        A(8, "Ruth", "Ru.", "Ru");
        A(9, "1 Samuel", "1Sam.", "1S", "1 Sam");
        A(10, "2 Samuel", "2Sam.", "2S", "2 Sam");
        A(11, "1 Rois", "1R.", "1R", "1 Rois");
        A(12, "2 Rois", "2R.", "2R", "2 Rois");
        A(13, "1 Chroniques", "1Ch.", "1Ch", "1 Chr");
        A(14, "2 Chroniques", "2Ch.", "2Ch", "2 Chr");
        A(15, "Esdras", "Esd.", "Esd", "Esdras");
        A(16, "Néhémie", "Nehemie", "Néh.", "Neh");
        A(17, "Esther", "Est.", "Est");
        A(18, "Job", "Jb.", "Jb");
        A(19, "Psaumes", "Psaume", "Ps.", "Ps", "Pss");
        A(20, "Proverbes", "Prov.", "Prv", "Pr");
        A(21, "Ecclésiaste", "Ecclesiaste", "Ecc.", "Ecc");
        A(22, "Cantique des cantiques", "Cantiques", "Cant.", "Ct");
        A(23, "Ésaïe", "Esaie", "Ésa.", "Es", "Is");
        A(24, "Jérémie", "Jeremie", "Jér.", "Jer");
        A(25, "Lamentations", "Lam.", "Lm");
        A(26, "Ézéchiel", "Ezechiel", "Ézé.", "Ez", "Eze");
        A(27, "Daniel", "Dn.", "Dn");
        A(28, "Osée", "Osee", "Os.", "Os");
        A(29, "Joël", "Joel", "Jl.", "Jl");
        A(30, "Amos", "Am.", "Am");
        A(31, "Abdias", "Abd.", "Abd", "Ob");
        A(32, "Jonas", "Jon.", "Jon", "Jn");
        A(33, "Michée", "Michee", "Mi.", "Mi");
        A(34, "Naoum", "Nahum", "Na.", "Na");
        A(35, "Habacuc", "Hab.", "Hab");
        A(36, "Sophonie", "Sofonie", "So.", "So");
        A(37, "Aggée", "Ag.", "Ag");
        A(38, "Zacharie", "Za.", "Za");
        A(39, "Malachie", "Ml.", "Ml");
        A(40, "Matthieu", "Matt.", "Mt", "Mt.");
        A(41, "Marc", "Mc", "Mc.", "Mk");
        A(42, "Luc", "Lc", "Lc.");
        A(43, "Jean", "Jn", "Jn.", "Jhn");
        A(44, "Actes", "Ac", "Ac.", "Act");
        A(45, "Romains", "Rm", "Rm.", "Ro");
        A(46, "1 Corinthiens", "1Co.", "1Co", "1 Co");
        A(47, "2 Corinthiens", "2Co.", "2Co", "2 Co");
        A(48, "Galates", "Ga.", "Ga");
        A(49, "Éphésiens", "Ephesiens", "Ep.", "Ep");
        A(50, "Philippiens", "Ph.", "Ph");
        A(51, "Colossiens", "Col.", "Col");
        A(52, "1 Thessaloniciens", "1Th.", "1Th", "1 Th");
        A(53, "2 Thessaloniciens", "2Th.", "2Th", "2 Th");
        A(54, "1 Timothée", "1Tm.", "1Tm", "1 Tm");
        A(55, "2 Timothée", "2Tm.", "2Tm", "2 Tm");
        A(56, "Tite", "Tit.", "Tit");
        A(57, "Philémon", "Phm.", "Phm");
        A(58, "Hébreux", "Hebr.", "He");
        A(59, "Jacques", "Jc.", "Jc", "Jas");
        A(60, "1 Pierre", "1P.", "1P", "1 Pi");
        A(61, "2 Pierre", "2P.", "2P", "2 Pi");
        A(62, "1 Jean", "1Jn.", "1Jn", "1 Je");
        A(63, "2 Jean", "2Jn.", "2Jn", "2 Je");
        A(64, "3 Jean", "3Jn.", "3Jn", "3 Je");
        A(65, "Jude", "Jd.", "Jd");
        A(66, "Apocalypse", "Apoc.", "Ap", "Apoc");

        // ---- Spanish ----
        A(1, "Génesis", "Genesis", "Gen.", "Gen");
        A(2, "Éxodo", "Exodo", "Éxo.", "Ex");
        A(3, "Levítico", "Levitico", "Lév.", "Lev");
        A(4, "Números", "Numeros", "Núm.", "Nm");
        A(5, "Deuteronomio", "Deut.", "Dt");
        A(6, "Josué", "Jos.", "Jos");
        A(7, "Jueces", "Jue.", "Jue");
        A(8, "Rut", "Rt.", "Rt");
        A(9, "1 Samuel", "1Sam.", "1Sm", "1 Sa");
        A(10, "2 Samuel", "2Sam.", "2Sm", "2 Sa");
        A(11, "1 Reyes", "1Re.", "1Re", "1 R");
        A(12, "2 Reyes", "2Re.", "2Re", "2 R");
        A(13, "1 Crónicas", "1Cr.", "1Cr", "1 Cr");
        A(14, "2 Crónicas", "2Cr.", "2Cr", "2 Cr");
        A(15, "Esdras", "Esd.", "Esd");
        A(16, "Nehemías", "Neh.", "Ne");
        A(17, "Ester", "Est.", "Est");
        A(18, "Job", "Jb.", "Jb");
        A(19, "Salmos", "Salmo", "Sal.", "Sal", "Salmos");
        A(20, "Proverbios", "Prov.", "Prv");
        A(21, "Eclesiastés", "Eclesiastes", "Ecl.", "Ec");
        A(22, "Cantares", "Cantar de los Cantares", "Cnt.", "Cnt", "Ct");
        A(23, "Isaías", "Isaias", "Isa.", "Is", "Is");
        A(24, "Jeremías", "Jeremias", "Jer.", "Jer");
        A(25, "Lamentaciones", "Lam.", "Lm");
        A(26, "Ezequiel", "Ezequiel", "Ez.", "Ez");
        A(27, "Daniel", "Dn.", "Dn");
        A(28, "Oseas", "Oseas", "Os.", "Os");
        A(29, "Joel", "Jl.", "Jl");
        A(30, "Amós", "Amos", "Am.", "Am");
        A(31, "Abdías", "Abdias", "Abd.", "Abd");
        A(32, "Jonás", "Jonas", "Jon.", "Jon");
        A(33, "Miqueas", "Miqueas", "Mi.", "Mi");
        A(34, "Nahum", "Na.", "Na");
        A(35, "Habacuc", "Hab.", "Hab");
        A(36, "Sofonías", "Sofonias", "Sof.", "Sof");
        A(37, "Hageo", "Hag.", "Hag");
        A(38, "Zacarías", "Zacarías", "Zac.", "Zac");
        A(39, "Malaquías", "Malaquías", "Mal.", "Mal");
        A(40, "Mateo", "Mat.", "Mt");
        A(41, "Marcos", "Mar.", "Mr", "Mk");
        A(42, "Lucas", "Luc.", "Lc");
        A(43, "Juan", "Jn", "Jn.", "Jhn");
        A(44, "Hechos", "Hch.", "Hch", "Hec");
        A(45, "Romanos", "Rom.", "Ro", "Rm");
        A(46, "1 Corintios", "1Co.", "1Co", "1 Co");
        A(47, "2 Corintios", "2Co.", "2Co", "2 Co");
        A(48, "Gálatas", "Gal.", "Ga");
        A(49, "Efesios", "Efe.", "Ef");
        A(50, "Filipenses", "Fil.", "Fl", "Fp");
        A(51, "Colosenses", "Col.", "Col");
        A(52, "1 Tesalonicenses", "1Ts.", "1Ts", "1 Tes");
        A(53, "2 Tesalonicenses", "2Ts.", "2Ts", "2 Tes");
        A(54, "1 Timoteo", "1Ti.", "1Ti", "1 Tim");
        A(55, "2 Timoteo", "2Ti.", "2Ti", "2 Tim");
        A(56, "Tito", "Tit.", "Tit");
        A(57, "Filemón", "Filemon", "Flm.", "Flm");
        A(58, "Hebreos", "Heb.", "He");
        A(59, "Santiago", "Stg.", "Stg", "St");
        A(60, "1 Pedro", "1Pe.", "1Pe", "1 Ped");
        A(61, "2 Pedro", "2Pe.", "2Pe", "2 Ped");
        A(62, "1 Juan", "1Jn.", "1Jn", "1 Ju");
        A(63, "2 Juan", "2Jn.", "2Jn", "2 Ju");
        A(64, "3 Juan", "3Jn.", "3Jn", "3 Ju");
        A(65, "Judas", "Jud.", "Jd");
        A(66, "Apocalipsis", "Apoc.", "Ap", "Apoc");

        // ---- Portuguese ----
        A(1, "Gênesis", "Genesis", "Gn.", "Gn");
        A(2, "Êxodo", "Exodo", "Êxo.", "Ex");
        A(3, "Levítico", "Levitico", "Lv.", "Lv");
        A(4, "Números", "Numeros", "Nm.", "Nm");
        A(5, "Deuteronômio", "Deuteronomio", "Dt.", "Dt");
        A(6, "Josué", "Jos.", "Jos");
        A(7, "Juízes", "Juizes", "Jz.", "Jz");
        A(8, "Rute", "Rut.", "Rt");
        A(9, "1 Samuel", "1Sm.", "1Sm", "1 Sa");
        A(10, "2 Samuel", "2Sm.", "2Sm", "2 Sa");
        A(11, "1 Reis", "1Rs.", "1Rs", "1 R");
        A(12, "2 Reis", "2Rs.", "2Rs", "2 R");
        A(13, "1 Crônicas", "1Cr.", "1Cr", "1 Cr");
        A(14, "2 Crônicas", "2Cr.", "2Cr", "2 Cr");
        A(15, "Esdras", "Ed.", "Ed", "Esd");
        A(16, "Neemias", "Ne.", "Ne");
        A(17, "Ester", "Et.", "Et");
        A(18, "Jo", "Jó", "Jó.", "Jo");
        A(19, "Salmos", "Salmo", "Sl.", "Sl", "Slmos");
        A(20, "Provérbios", "Proverbios", "Pv.", "Pv");
        A(21, "Eclesiastes", "Ec.", "Ec");
        A(22, "Cânticos", "Cânticos dos Cânticos", "Ct.", "Ct");
        A(23, "Oseias", "Os.", "Os");
        A(24, "Isaías", "Isaias", "Is.", "Is");
        A(25, "Jeremias", "Jr.", "Jr");
        A(26, "Lamentações", "Lm.", "Lm");
        A(27, "Ezequiel", "Ez.", "Ez");
        A(28, "Daniel", "Dn.", "Dn");
        A(29, "Oseias", "Os.", "Os");
        A(30, "Joel", "Jl.", "Jl");
        A(31, "Amós", "Amós", "Am.", "Am");
        A(32, "Jonas", "Jn.", "Jn");
        A(33, "Miqueias", "Mq.", "Mq");
        A(34, "Naum", "Na.", "Na");
        A(35, "Habacuque", "Hc.", "Hc");
        A(36, "Sofonias", "Sf.", "Sf");
        A(37, "Ageu", "Ag.", "Ag");
        A(38, "Zacarias", "Zc.", "Zc");
        A(39, "Malaquias", "Ml.", "Ml");
        A(40, "Mateus", "Mt.", "Mt");
        A(41, "Marcos", "Mc.", "Mc");
        A(42, "Lucas", "Lc.", "Lc");
        A(43, "João", "Jo.", "Jo", "Joa");
        A(44, "Atos", "At.", "At");
        A(45, "Romanos", "Rm.", "Rm", "Ro");
        A(46, "1 Coríntios", "1Co.", "1Co", "1 Co");
        A(47, "2 Coríntios", "2Co.", "2Co", "2 Co");
        A(48, "Gálatas", "Gl.", "Gl");
        A(49, "Efésios", "Ef.", "Ef");
        A(50, "Filipenses", "Fp.", "Fp", "Fl");
        A(51, "Colossenses", "Cl.", "Cl");
        A(52, "1 Tessalonicenses", "1Ts.", "1Ts", "1 Tes");
        A(53, "2 Tessalonicenses", "2Ts.", "2Ts", "2 Tes");
        A(54, "1 Timóteo", "1Tm.", "1Tm", "1 Tim");
        A(55, "2 Timóteo", "2Tm.", "2Tm", "2 Tim");
        A(56, "Tito", "Tt.", "Tt");
        A(57, "Filemom", "Fm.", "Fm");
        A(58, "Hebreus", "Hb.", "Hb");
        A(59, "Tiago", "Tg.", "Tg");
        A(60, "1 Pedro", "1Pe.", "1Pe", "1 Ped");
        A(61, "2 Pedro", "2Pe.", "2Pe", "2 Ped");
        A(62, "1 João", "1Jo.", "1Jo", "1 João");
        A(63, "2 João", "2Jo.", "2Jo", "2 João");
        A(64, "3 João", "3Jo.", "3Jo", "3 João");
        A(65, "Judas", "Jd.", "Jd");
        A(66, "Apocalipse", "Ap", "Apoc");

        // ---- Italian ----
        A(1, "Genesi", "Gen.", "Gen");
        A(2, "Esodo", "Es.", "Es");
        A(3, "Levitico", "Lev.", "Lev");
        A(4, "Numeri", "Num.", "Nm");
        A(5, "Deuteronomio", "Dt.", "Dt");
        A(6, "Giosuè", "Gios.", "Gs");
        A(7, "Giudici", "Gdc.", "Gdc");
        A(8, "Rut", "Rt.", "Rt");
        A(9, "1 Samuele", "1Sam.", "1Sm", "1 Sa");
        A(10, "2 Samuele", "2Sam.", "2Sm", "2 Sa");
        A(11, "1 Re", "1Re.", "1Re", "1 R");
        A(12, "2 Re", "2Re.", "2Re", "2 R");
        A(13, "1 Cronache", "1Cr.", "1Cr", "1 Cr");
        A(14, "2 Cronache", "2Cr.", "2Cr", "2 Cr");
        A(15, "Esdra", "Esd.", "Esd");
        A(16, "Neemia", "Ne.", "Ne");
        A(17, "Ester", "Est.", "Est");
        A(18, "Giobbe", "Gb.", "Gb");
        A(19, "Salmi", "Salmo", "Sal.", "Sal", "Sl");
        A(20, "Proverbi", "Pr.", "Pr");
        A(21, "Ecclesiaste", "Ec.", "Ec");
        A(22, "Cantico dei Cantici", "Ct.", "Ct");
        A(23, "Isaia", "Is.", "Is");
        A(24, "Geremia", "Ger.", "Ger");
        A(25, "Lamentazioni", "Lam.", "Lm");
        A(26, "Ezechiele", "Ez.", "Ez");
        A(27, "Daniele", "Dn.", "Dn");
        A(28, "Osea", "Os.", "Os");
        A(29, "Gioele", "Gl.", "Gl");
        A(30, "Amos", "Am.", "Am");
        A(31, "Ovadia", "Ovd.", "Ovd");
        A(32, "Giona", "Gn.", "Gn");
        A(33, "Michea", "Mi.", "Mi");
        A(34, "Nahum", "Na.", "Na");
        A(35, "Abacuc", "Abc.", "Abc");
        A(36, "Sofonia", "Sof.", "Sof");
        A(37, "Agggeo", "Ag.", "Ag");
        A(38, "Zaccaria", "Za.", "Za");
        A(39, "Malachia", "Ml.", "Ml");
        A(40, "Matteo", "Mt.", "Mt");
        A(41, "Marco", "Mc.", "Mc", "Mk");
        A(42, "Luca", "Lc.", "Lc");
        A(43, "Giovanni", "Gv.", "Gv", "Gio");
        A(44, "Atti", "At.", "At");
        A(45, "Romani", "Rm.", "Rm", "Ro");
        A(46, "1 Corinzi", "1Co.", "1Co", "1 Co");
        A(47, "2 Corinzi", "2Co.", "2Co", "2 Co");
        A(48, "Galati", "Gal.", "Gal");
        A(49, "Efesini", "Ef.", "Ef");
        A(50, "Filippesi", "Fil.", "Fl", "Fp");
        A(51, "Colossesi", "Col.", "Col");
        A(52, "1 Tessalonicesi", "1Ts.", "1Ts", "1 Tes");
        A(53, "2 Tessalonicesi", "2Ts.", "2Ts", "2 Tes");
        A(54, "1 Timoteo", "1Tm.", "1Tm", "1 Tim");
        A(55, "2 Timoteo", "2Tm.", "2Tm", "2 Tim");
        A(56, "Tito", "Tt.", "Tt");
        A(57, "Filemone", "Fm.", "Fm");
        A(58, "Ebrei", "Eb.", "Eb");
        A(59, "Giacomo", "Gc.", "Gc");
        A(60, "1 Pietro", "1Pt.", "1Pt", "1 Pet");
        A(61, "2 Pietro", "2Pt.", "2Pt", "2 Pet");
        A(62, "1 Giovanni", "1Gv.", "1Gv", "1 Gio");
        A(63, "2 Giovanni", "2Gv.", "2Gv", "2 Gio");
        A(64, "3 Giovanni", "3Gv.", "3Gv", "3 Gio");
        A(65, "Giuda", "Gd.", "Gd");
        A(66, "Apocalisse", "Ap", "Apoc");

        // ---- Dutch ----
        A(1, "Genesis", "Gen.", "Gen");
        A(2, "Exodus", "Ex.", "Ex");
        A(3, "Leviticus", "Lev.", "Lev");
        A(4, "Numeri", "Num.", "Nm");
        A(5, "Deuteronomium", "Deut.", "Dt");
        A(6, "Jozua", "Joz.", "Jos");
        A(7, "Rechters", "Richt.", "Ri", "Rech");
        A(8, "Ruth", "Rt.", "Rt");
        A(9, "1 Samuel", "1Sam.", "1Sm", "1 Sa");
        A(10, "2 Samuel", "2Sam.", "2Sm", "2 Sa");
        A(11, "1 Koningen", "1Kon.", "1Kon", "1 Kg");
        A(12, "2 Koningen", "2Kon.", "2Kon", "2 Kg");
        A(13, "1 Kronieken", "1Krn.", "1Krn", "1 Krn");
        A(14, "2 Kronieken", "2Krn.", "2Krn", "2 Krn");
        A(15, "Ezra", "Esdras", "Esd.", "Esd");
        A(16, "Nehemia", "Neh.", "Ne");
        A(17, "Esther", "Est.", "Est");
        A(18, "Job", "Jb.", "Jb");
        A(19, "Psalmen", "Psalm", "Ps.", "Ps", "Pss");
        A(20, "Spreuken", "Spr.", "Spr");
        A(21, "Prediker", "Pred.", "Pred");
        A(22, "Hooglied", "Hld.", "Hld");
        A(23, "Jesaja", "Jes.", "Jes");
        A(24, "Jeremia", "Jer.", "Jer");
        A(25, "Klaagliederen", "Klaaglied", "Kl.", "Kl");
        A(26, "Ezechiël", "Ezech.", "Ezech");
        A(27, "Daniël", "Dan.", "Dan");
        A(28, "Hosea", "Hos.", "Hos");
        A(29, "Joël", "Jl.", "Jl");
        A(30, "Amos", "Am.", "Am");
        A(31, "Obadja", "Obd.", "Obd");
        A(32, "Jona", "Jon.", "Jon");
        A(33, "Micha", "Mi.", "Mi");
        A(34, "Nahum", "Na.", "Na");
        A(35, "Habakuk", "Hab.", "Hab");
        A(36, "Sefanja", "Sef.", "Sef");
        A(37, "Haggaï", "Hag.", "Hag");
        A(38, "Zacharia", "Zach.", "Zach");
        A(39, "Malachi", "Mal.", "Mal");
        A(40, "Matteüs", "Matthéüs", "Mat.", "Mat");
        A(41, "Markus", "Mark.", "Mk.", "Mk");
        A(42, "Lukas", "Luk.", "Lk.", "Lk");
        A(43, "Johannes", "Joh.", "Joh", "Jh.");
        A(44, "Handelingen", "Hand.", "Hand", "Hd");
        A(45, "Romeinen", "Rom.", "Rm", "Rm.");
        A(46, "1 Korintiërs", "1Kor.", "1Kor", "1 Kor");
        A(47, "2 Korintiërs", "2Kor.", "2Kor", "2 Kor");
        A(48, "Galaten", "Gal.", "Gal");
        A(49, "Efeziërs", "Efez.", "Ef");
        A(50, "Filippenzen", "Fil.", "Fil", "Fp");
        A(51, "Kolossenzen", "Kol.", "Kol");
        A(52, "1 Thessalonicenzen", "1Thess.", "1Thess", "1Th");
        A(53, "2 Thessalonicenzen", "2Thess.", "2Thess", "2Th");
        A(54, "1 Timoteüs", "1Tim.", "1Tim", "1 Tim");
        A(55, "2 Timoteüs", "2Tim.", "2Tim", "2 Tim");
        A(56, "Titus", "Tit.", "Tit");
        A(57, "Filemon", "Fm.", "Fm");
        A(58, "Hebreeën", "Hebr.", "Heb");
        A(59, "Jakobus", "Jak.", "Jak");
        A(60, "1 Petrus", "1Petr.", "1Petr", "1 Pet");
        A(61, "2 Petrus", "2Petr.", "2Petr", "2 Pet");
        A(62, "1 Johannes", "1Joh.", "1Joh", "1 Joh");
        A(63, "2 Johannes", "2Joh.", "2Joh", "2 Joh");
        A(64, "3 Johannes", "3Joh.", "3Joh", "3 Joh");
        A(65, "Judas", "Jud.", "Jud");
        A(66, "Openbaring", "Openb.", "Op", "Openb");

        // ---- Russian ----
        A(1, "Бытие", "Быт", "Быт.");
        A(2, "Исход", "Исх", "Исх.");
        A(3, "Левит", "Лев", "Лев.");
        A(4, "Числа", "Числ", "Числ.");
        A(5, "Второзаконие", "Втор", "Втор.");
        A(6, "Книга Иисуса Навина", "Иисус Навин", "Нав", "Нав.");
        A(7, "Судьи", "Суд", "Суд.");
        A(8, "Руфь", "Рф", "Рф.");
        A(9, "1 Царств", "1Цар", "1 Цар.");
        A(10, "2 Царств", "2Цар", "2 Цар.");
        A(11, "1 Царств", "1Цар", "3 Царств", "3Цар");
        A(12, "2 Царств", "2Цар", "4 Царств", "4Цар");
        A(13, "1 Паралипоменон", "1 Пар", "1Пар", "1 Пар.");
        A(14, "2 Паралипоменон", "2 Пар", "2Пар", "2 Пар.");
        A(15, "Ездра", "Езд", "Езд.");
        A(16, "Неемия", "Неем", "Неем.");
        A(17, "Есфирь", "Есф", "Есф.");
        A(18, "Иов", "Иов", "Иов.");
        A(19, "Псалтирь", "Псалт.", "Пс", "Пс.", "Псал", "Псалм.");
        A(20, "Притчи", "Прит", "Прит.");
        A(21, "Еккезиаст", "Еккл", "Еккл.");
        A(22, "Песнь Песней", "Песнь", "Песн", "Песн.");
        A(23, "Исаия", "Ис", "Ис.");
        A(24, "Иеремия", "Иер", "Иер.");
        A(25, "Плач Иеремии", "Плач", "Плач.");
        A(26, "Иезекииль", "Иез", "Иез.");
        A(27, "Даниил", "Дан", "Дан.");
        A(28, "Осия", "Ос", "Ос.");
        A(29, "Иоиль", "Иоил", "Иоил.");
        A(30, "Амос", "Ам", "Ам.");
        A(31, "Авдий", "Авд", "Авд.");
        A(32, "Иона", "Ион", "Ион.");
        A(33, "Михей", "Мих", "Мих.");
        A(34, "Наум", "Наум", "Наум.");
        A(35, "Аввакум", "Авв", "Авв.");
        A(36, "Софония", "Соф", "Соф.");
        A(37, "Аггей", "Агг", "Агг.");
        A(38, "Захария", "Зах", "Зах.");
        A(39, "Малахия", "Мал", "Мал.");
        A(40, "Матфея", "Евангелие от Матфея", "Мф", "Мф.");
        A(41, "Марка", "Евангелие от Марка", "Мк", "Мк.");
        A(42, "Луки", "Евангелие от Луки", "Лк", "Лк.");
        A(43, "Иоанна", "Евангелие от Иоанна", "Ин", "Ин.", "Иоан");
        A(44, "Деяния", "Деян", "Деян.");
        A(45, "Римлянам", "Рим", "Рим.");
        A(46, "1 Коринфянам", "1Кор", "1 Кор.");
        A(47, "2 Коринфянам", "2Кор", "2 Кор.");
        A(48, "Галатам", "Гал", "Гал.");
        A(49, "Ефесянам", "Еф", "Еф.");
        A(50, "Филиппийцам", "Флп", "Флп.");
        A(51, "Колоссянам", "Кол", "Кол.");
        A(52, "1 Фессалоникийцам", "1Фес", "1 Фес.");
        A(53, "2 Фессалоникийцам", "2Фес", "2 Фес.");
        A(54, "1 Тимофею", "1Тим", "1 Тим.");
        A(55, "2 Тимофею", "2Тим", "2 Тим.");
        A(56, "Титу", "Тит", "Тит.");
        A(57, "Филимону", "Флм", "Флм.");
        A(58, "Евреям", "Евр", "Евр.");
        A(59, "Иакова", "Иак", "Иак.");
        A(60, "1 Петра", "1Пет", "1 Пет.");
        A(61, "2 Петра", "2Пет", "2 Пет.");
        A(62, "1 Иоанна", "1Ин", "1 Ин.");
        A(63, "2 Иоанна", "2Ин", "2 Ин.");
        A(64, "3 Иоанна", "3Ин", "3 Ин.");
        A(65, "Иуды", "Иуд", "Иуд.");
        A(66, "Откровение", "Откр", "Откр.", "Апокалипсис");

        // ---- Vietnamese ----
        A(1, "Sáng Thế Ký", "Sáng Thế", "St");
        A(2, "Xuất Ê-díp-tô Ký", "Xuất Ai-cập", "Xx");
        A(3, "Lê-vi Ký", "Lê-vi");
        A(4, "Dân Số Ký", "Dân Số", "Ds");
        A(5, "Phục Truyền Luật Lệ Ký", "Phục Truyền", "Pt");
        A(6, "Giô-suê", "Giô-suê");
        A(7, "Các Quan Xét", "Quan Xét", "Qx");
        A(8, "Ru-tô", "Ru-tô", "Rt");
        A(9, "1 Sa-mu-ên", "1Sa", "1 Sa-mu-ên");
        A(10, "2 Sa-mu-ên", "2Sa", "2 Sa-mu-ên");
        A(11, "1 Các Vua", "1V", "1 Các Vua");
        A(12, "2 Các Vua", "2V", "2 Các Vua");
        A(13, "1 Các Quan Trị", "1Ct", "1 Các Quan Trị");
        A(14, "2 Các Quan Trị", "2Ct", "2 Các Quan Trị");
        A(15, "Ê-xơ-ra", "Ezr", "Ê-xơ-ra");
        A(16, "Nê-hê-mi", "Neh", "Nê-hê-mi");
        A(17, "Ê-xơ-tê", "Est", "Ê-xơ-tê");
        A(18, "Gióp", "Job", "Gióp");
        A(19, "Thi Thiên", "Thi thiên", "Tt", "Thi");
        A(20, "Châm Ngôn", "Châm ngôn", "Cn");
        A(21, "Truyền Đạo", "Truyền đạo", "Td");
        A(22, "Nhã Ca", "Nhã ca", "Nc");
        A(23, "Ê-sai", "Is", "Ê-sai");
        A(24, "Giê-rê-mi", "Jer", "Giê-rê-mi");
        A(25, "Ca Thương", "Ca thương", "Ct");
        A(26, "Ê-xê-chi-ên", "Ezk", "Ê-xê-chi-ên");
        A(27, "Đa-ni-ên", "Dan", "Đa-ni-ên");
        A(28, "Ô-sê", "Hos", "Ô-sê");
        A(29, "Giô-ên", "Joel", "Giô-ên");
        A(30, "A-mốt", "Amos", "A-mốt");
        A(31, "Áp-đum", "Obad", "Áp-đum");
        A(32, "Giô-na", "Jonah", "Giô-na");
        A(33, "Mi-chê", "Mic", "Mi-chê");
        A(34, "Na-hum", "Nah", "Na-hum");
        A(35, "Ha-ba-cúc", "Hab", "Ha-ba-cúc");
        A(36, "Sô-phô-ni", "Zeph", "Sô-phô-ni");
        A(37, "Ha-gai", "Hag", "Ha-gai");
        A(38, "Xa-cha-ri", "Zech", "Xa-cha-ri");
        A(39, "Ma-la-chi", "Mal", "Ma-la-chi");
        A(40, "Ma-thi-ơ", "Mt", "Ma-thi-ơ");
        A(41, "Mác", "Mk", "Mác");
        A(42, "Lu-ca", "Lk", "Lu-ca");
        A(43, "Giăng", "Jn", "Giăng");
        A(44, "Công Vụ", "Cv", "Công Vụ");
        A(45, "Rô-ma", "Rm", "Rô-ma");
        A(46, "1 Cô-rinh-tô", "1Co", "1 Cô-rinh-tô");
        A(47, "2 Cô-rinh-tô", "2Co", "2 Cô-rinh-tô");
        A(48, "Ga-la-ti", "Gal", "Ga-la-ti");
        A(49, "Ê-phê-sô", "Eph", "Ê-phê-sô");
        A(50, "Phi-líp", "Phil", "Phi-líp");
        A(51, "Cô-lô-se", "Col", "Cô-lô-se");
        A(52, "1 Tê-sa-lô-ni-ca", "1Th", "1 Tê-sa-lô-ni-ca");
        A(53, "2 Tê-sa-lô-ni-ca", "2Th", "2 Tê-sa-lô-ni-ca");
        A(54, "1 Ti-mô-thê", "1Ti", "1 Ti-mô-thê");
        A(55, "2 Ti-mô-thê", "2Ti", "2 Ti-mô-thê");
        A(56, "Tít", "Tit", "Tít");
        A(57, "Phi-lê-môn", "Phm", "Phi-lê-môn");
        A(58, "Hê-bơ-rơ", "Heb", "Hê-bơ-rơ");
        A(59, "Gia-cơ", "Jas", "Gia-cơ");
        A(60, "1 Phi-e-rơ", "1Pe", "1 Phi-e-rơ");
        A(61, "2 Phi-e-rơ", "2Pe", "2 Phi-e-rơ");
        A(62, "1 Giăng", "1Jn", "1 Giăng");
        A(63, "2 Giăng", "2Jn", "2 Giăng");
        A(64, "3 Giăng", "3Jn", "3 Giăng");
        A(65, "Giu-đe", "Jud", "Giu-đe");
        A(66, "Khải Huyền", "Khải huyền", "Rv", "Khải");

        // ---- Indonesian ----
        A(1, "Kejadian", "Kej.", "Kej");
        A(2, "Keluaran", "Kel.", "Kel");
        A(3, "Imamat", "Im.", "Im");
        A(4, "Bilangan", "Bil.", "Bil");
        A(5, "Ulangan", "Ulg.", "Ulg");
        A(6, "Yosua", "Yos.", "Yos");
        A(7, "Hakim-hakim", "Hakim", "Hak.", "Hak");
        A(8, "Rut", "Rt.", "Rt");
        A(9, "1 Samuel", "1Sam.", "1Sm", "1 Sa");
        A(10, "2 Samuel", "2Sam.", "2Sm", "2 Sa");
        A(11, "1 Raja-raja", "1Raj.", "1Raj", "1 Rj");
        A(12, "2 Raja-raja", "2Raj.", "2Raj", "2 Rj");
        A(13, "1 Tawarikh", "1Tawarikh", "1Taw.", "1Taw");
        A(14, "2 Tawarikh", "2Tawarikh", "2Taw.", "2Taw");
        A(15, "Ezra", "Ezr.", "Ezr");
        A(16, "Nehemia", "Neh.", "Ne");
        A(17, "Ester", "Est.", "Est");
        A(18, "Ayub", "Ayub", "Ayb", "Job");
        A(19, "Mazmur", "Mazmur", "Maz.", "Mz", "Maz");
        A(20, "Amsal", "Ams.", "Ams");
        A(21, "Pengkhotbah", "Pkh.", "Pkh");
        A(22, "Kidung Agung", "Kid.", "Kid");
        A(23, "Yesaya", "Yes.", "Yes");
        A(24, "Yeremia", "Yer.", "Yer");
        A(25, "Ratapan", "Rat.", "Rat");
        A(26, "Yehezkiel", "Yeh.", "Yeh");
        A(27, "Daniel", "Dan.", "Dn");
        A(28, "Hosea", "Hos.", "Hos");
        A(29, "Yoel", "Yl.", "Yl");
        A(30, "Amos", "Am.", "Am");
        A(31, "Obaja", "Ob.", "Ob");
        A(32, "Yunus", "Yun.", "Yun");
        A(33, "Mikha", "Mi.", "Mi");
        A(34, "Nahum", "Na.", "Na");
        A(35, "Habakuk", "Hab.", "Hab");
        A(36, "Zefanya", "Zef.", "Zef");
        A(37, "Hagai", "Hag.", "Hag");
        A(38, "Zakharia", "Zak.", "Zak");
        A(39, "Maleakhi", "Mal.", "Mal");
        A(40, "Matius", "Mat.", "Mat");
        A(41, "Markus", "Mrk.", "Mrk", "Mk");
        A(42, "Lukas", "Luk.", "Luk", "Lk");
        A(43, "Yohanes", "Yoh.", "Yoh", "Yoh");
        A(44, "Kisah Para Rasul", "Kis.", "Kis", "Act");
        A(45, "Roma", "Rm.", "Rm", "Ro");
        A(46, "1 Korintus", "1Kor.", "1Kor", "1 Kor");
        A(47, "2 Korintus", "2Kor.", "2Kor", "2 Kor");
        A(48, "Galatia", "Gal.", "Gal");
        A(49, "Efesus", "Ef.", "Ef");
        A(50, "Filipi", "Flp.", "Flp", "Fp");
        A(51, "Kolose", "Kol.", "Kol");
        A(52, "1 Tesalonika", "1Tes.", "1Tes", "1 Th");
        A(53, "2 Tesalonika", "2Tes.", "2Tes", "2 Th");
        A(54, "1 Timotius", "1Tim.", "1Tim", "1 Tim");
        A(55, "2 Timotius", "2Tim.", "2Tim", "2 Tim");
        A(56, "Titus", "Tit.", "Tit");
        A(57, "Filemon", "Flm.", "Flm");
        A(58, "Ibrani", "Ibr.", "Ibr", "Heb");
        A(59, "Yakobus", "Yak.", "Yak");
        A(60, "1 Petrus", "1Ptr.", "1Ptr", "1 Pet");
        A(61, "2 Petrus", "2Ptr.", "2Ptr", "2 Pet");
        A(62, "1 Yohanes", "1Yoh.", "1Yoh", "1 Yoh");
        A(63, "2 Yohanes", "2Yoh.", "2Yoh", "2 Yoh");
        A(64, "3 Yohanes", "3Yoh.", "3Yoh", "3 Yoh");
        A(65, "Yudas", "Yud.", "Yud", "Jude");
        A(66, "Wahyu", "Why.", "Why", "Rev");

        // Allow separators after a leading numeral: "1Ch" also matches
        // "1 Ch", "1.Ch", "1-Ch", etc.
        var spaced = new List<(string Key, int Book)>();
        foreach (var kv in Aliases)
            if (kv.Key.Length > 2 && char.IsDigit(kv.Key[0]) && char.IsLetter(kv.Key[1]))
                foreach (var sep in new[] { " ", ". ", ".", "-" })
                    spaced.Add((kv.Key[0] + sep + kv.Key[1..], kv.Value));
        foreach (var (k, v) in spaced)
            if (!Aliases.ContainsKey(k)) Aliases[k] = v;

        // Roman-numeral prefixes for numbered books: "II Pet. 1:21",
        // "I John 3:16", "II Thess. 2". Derived from every digit-led alias.
        var extra = new List<(string Key, int Book)>();
        foreach (var kv in Aliases)
        {
            var m = Regex.Match(kv.Key, @"^([123])(?:\s*[.\-]?\s*)(?<r>.+)$");
            if (!m.Success) continue;
            var rn = m.Groups[1].Value == "1" ? "I" : m.Groups[1].Value == "2" ? "II" : "III";
            var rest = m.Groups["r"].Value;
            foreach (var form in new[] { rn + " " + rest, rn + rest, rn + "." + rest, rn + "-" + rest })
                if (!Aliases.ContainsKey(form)) extra.Add((form, kv.Value));
        }
        foreach (var (k, v) in extra) Aliases[k] = v;
    }

    // ---------------- Regexes ----------------

    private static string AliasPattern
    {
        get
        {
            if (_aliasPattern == null)
            {
                InitAliases();
                var parts = Aliases.Keys.OrderByDescending(k => k.Length)
                    .Select(Regex.Escape);
                _aliasPattern = string.Join("|", parts);
            }
            return _aliasPattern;
        }
    }
    private static string? _aliasPattern;

    // Book tokens that may follow a bare number inside a reference tail:
    // all aliases plus the "bare" forms of numbered books ("2Kgs"→"Kgs",
    // "2 Kings"→"Kings", "1. Mose"→"Mose") so that "; 2 Kgs 1" is not
    // mistaken for a verse-list continuation of the previous reference.
    private static string? _tailBookPattern;
    private static string TailBookPattern
    {
        get
        {
            if (_tailBookPattern == null)
            {
                InitAliases();
                var set = new SortedSet<string>(StringComparer.Ordinal);
                foreach (var k in Aliases.Keys) set.Add(k);
                foreach (var k in Aliases.Keys)
                {
                    var m = Regex.Match(k, @"^\d+\s*[.\-]?\s*(?<r>.+)$");
                    if (m.Success) set.Add(m.Groups["r"].Value);
                }
                _tailBookPattern = string.Join("|",
                    set.OrderByDescending(x => x.Length).Select(Regex.Escape));
            }
            return _tailBookPattern;
        }
    }

    // ---------------- Language-aware notation ----------------

    /// <summary>Which reference notations are enabled for a module language.</summary>
    private sealed class LangSpec
    {
        public string Key = "";
        public bool Kr = true;          // 장/章/절/節/节 chapter-verse markers
        public string ConjPre = "";     // conjunction alternation for ,.;-prefixed items (each alt ends with \s+)
        public string ConjSp = "";      // conjunction alternation for space-separated items
        public string Bis = "";         // bis-range word fragment ("" disables)
        public string Verse = "";       // verse keyword fragment ("" disables)
        public string CommaPre = "";    // conjunction alternation before "N,M" ("" = only ;/( prefixes)
        public bool CommaChV = true;    // bookless "ch,v" after ; or ( enabled
    }

    // Builds a case-flexible first-letter alternation for a word:
    // "und" → "[Uu]nd", "u." → "[Uu]\.", "et" → "[Ee]t".
    private static string WordAlt(params string[] words) =>
        string.Join("|", words.Select(w =>
        {
            var e = Regex.Escape(w);
            return w.Length > 0 && char.IsLetter(w[0])
                ? $"[{char.ToUpperInvariant(w[0])}{char.ToLowerInvariant(w[0])}]{e[1..]}"
                : e;
        }));

    private static LangSpec MakeSpec(string key, bool kr, string[] conjs,
        string[] bis, string verse, string[] commaConjs, bool commaChV)
    {
        var all = new List<string> { "and", "or" };
        all.AddRange(conjs);
        return new LangSpec
        {
            Key = key,
            Kr = kr,
            ConjPre = string.Join("|", all.Select(w => WordAlt(w) + "\\s+")),
            ConjSp = WordAlt(all.ToArray()),
            Bis = bis.Length == 0 ? "" : WordAlt(bis),
            Verse = verse,
            CommaPre = commaConjs.Length == 0 ? "" : WordAlt(commaConjs),
            CommaChV = commaChV,
        };
    }

    // Universal = every notation enabled (default for undetected modules).
    private static readonly LangSpec SpecUnd = MakeSpec("und", true,
        new[] { "und", "u.", "oder", "mit" }, new[] { "bis" }, "[Vv]erses?",
        new[] { "und", "u.", "oder" }, true);
    private static readonly LangSpec SpecKor = MakeSpec("kor", true,
        new[] { "과", "와" }, Array.Empty<string>(), "", Array.Empty<string>(), false);
    private static readonly LangSpec SpecCjk = MakeSpec("cjk", true,
        new[] { "和", "与", "と", "および" }, Array.Empty<string>(), "",
        Array.Empty<string>(), false);
    private static readonly LangSpec SpecDeu = MakeSpec("deu", false,
        new[] { "und", "u.", "oder", "mit" }, new[] { "bis" }, "[Vv]ers(?:e|en)?",
        new[] { "und", "u.", "oder", "mit" }, true);
    private static readonly LangSpec SpecFra = MakeSpec("fra", false,
        new[] { "et", "ou" }, Array.Empty<string>(), "[Vv]ersets?",
        new[] { "et", "ou" }, true);
    private static readonly LangSpec SpecSpa = MakeSpec("spa", false,
        new[] { "y", "o", "u", "e" }, Array.Empty<string>(), "[Vv]ersos?",
        new[] { "y", "o", "u" }, true);
    private static readonly LangSpec SpecPor = MakeSpec("por", false,
        new[] { "e", "ou" }, Array.Empty<string>(), "[Vv]ersos?",
        new[] { "e", "ou" }, true);
    private static readonly LangSpec SpecIta = MakeSpec("ita", false,
        new[] { "e", "o", "u" }, Array.Empty<string>(), "[Vv]ersett[oi]?",
        new[] { "e", "o" }, true);
    private static readonly LangSpec SpecNld = MakeSpec("nld", false,
        new[] { "en", "of" }, new[] { "tot" }, "[Vv]ers(?:en)?",
        new[] { "en", "of" }, true);
    private static readonly LangSpec SpecDan = MakeSpec("dan", false,
        new[] { "og" }, new[] { "til" }, "[Vv]ers(?:et)?", new[] { "og" }, true);
    private static readonly LangSpec SpecSwe = MakeSpec("swe", false,
        new[] { "och" }, new[] { "till" }, "[Vv]ers(?:et)?", new[] { "och" }, true);
    private static readonly LangSpec SpecFin = MakeSpec("fin", false,
        new[] { "ja" }, new[] { "asti" }, "[Jj]ak(?:e|en|et)?|[Vv]ers(?:e|en)?",
        new[] { "ja" }, true);
    private static readonly LangSpec SpecEll = MakeSpec("ell", false,
        new[] { "και" }, Array.Empty<string>(), "[Σσ]τίχ\\w*|[Εε]δάφι\\w*",
        new[] { "και" }, true);
    private static readonly LangSpec SpecEng = MakeSpec("eng", false,
        Array.Empty<string>(), Array.Empty<string>(), "[Vv]erses?",
        Array.Empty<string>(), true);

    private static readonly Dictionary<string, LangSpec> LangSpecs = new()
    {
        ["kor"] = SpecKor, ["zho"] = SpecCjk, ["jpn"] = SpecCjk,
        ["deu"] = SpecDeu, ["fra"] = SpecFra, ["spa"] = SpecSpa,
        ["por"] = SpecPor, ["ita"] = SpecIta, ["nld"] = SpecNld,
        ["dan"] = SpecDan, ["no"] = SpecDan, ["swe"] = SpecSwe,
        ["fin"] = SpecFin, ["ell"] = SpecEll, ["eng"] = SpecEng,
    };

    /// <summary>Maps a module Language value ("de", "deu", "de-DE", …) to a
    /// canonical code, or "" when unrecognized.</summary>
    public static string CanonicalLang(string? lang)
    {
        var l = (lang ?? "").Trim().ToLowerInvariant();
        var dash = l.IndexOfAny(new[] { '-', '_' });
        if (dash > 0) l = l[..dash];
        return l switch
        {
            "ko" or "kor" => "kor",
            "en" or "eng" => "eng",
            "de" or "ger" or "deu" => "deu",
            "fr" or "fre" or "fra" => "fra",
            "es" or "spa" => "spa",
            "pt" or "por" => "por",
            "it" or "ita" => "ita",
            "nl" or "dut" or "nld" => "nld",
            "da" or "dan" => "dan",
            "no" or "nor" or "nb" or "nn" => "no",
            "sv" or "swe" => "swe",
            "fi" or "fin" => "fin",
            "el" or "ell" or "gre" => "ell",
            "zh" or "zho" or "chi" => "zho",
            "ja" or "jpn" => "jpn",
            _ => "",
        };
    }

    private static LangSpec SpecFor(string? lang)
    {
        var c = CanonicalLang(lang);
        return c.Length > 0 && LangSpecs.TryGetValue(c, out var s) ? s : SpecUnd;
    }

    // High-frequency function-word lists used to guess a module's language
    // from its text when the Details table carries no usable Language code.
    // Words that are also common English words ("is", "in", "die", "son",
    // "do", "met"…) are deliberately excluded to avoid false positives.
    private static readonly string[] ScoreDeu =
    {
        "und", "der", "das", "ist", "mit", "für", "auf", "den", "dem", "des",
        "ein", "eine", "einen", "einem", "einer", "keinen", "keine", "nicht",
        "auch", "bis", "im", "zu", "von", "sich", "werden", "aus", "bei",
        "nach", "wie", "nur", "über", "noch", "schon", "sehr", "hier", "dort",
        "wenn", "dann", "aber", "oder", "denn", "weil", "dass", "mehr", "sind",
        "war", "hat", "haben", "sein", "ihm", "ihn", "ihr", "ihre", "mich",
        "dich", "mir", "dir", "uns", "als", "ob", "falls", "während", "bevor",
        "obwohl", "jedoch", "dennoch", "eigentlich", "vielleicht", "ganz",
        "manche", "etliche", "dieser", "diese", "welcher", "welche", "jeder",
        "jede", "alle", "nichts", "jemand", "etwas", "wo", "wann", "warum",
        "gott", "herr", "geist",
    };
    private static readonly string[] ScoreFra =
    {
        "le", "la", "les", "des", "une", "est", "sont", "dans", "pour", "avec",
        "pas", "sur", "nous", "vous", "être", "qui", "que", "ne", "sa", "son",
        "ses", "au", "aux", "du", "en", "et", "il", "elle", "ce", "cette",
        "comme", "plus", "tout", "mais", "donc", "aussi", "très", "bien",
        "peut", "doit", "fait", "avoir", "dieu", "seigneur", "esprit", "foi",
        "de", "que", "me", "te", "un", "ou", "où", "si", "car", "ni", "alors",
        "ainsi", "voici", "voila", "peu", "beaucoup", "trop", "assez", "encore",
        "deja", "toujours", "jamais", "souvent", "parfois", "ici", "cela",
        "ceci", "ceux", "celles",
    };
    private static readonly string[] ScoreSpa =
    {
        "el", "los", "las", "del", "una", "en", "y", "o", "con", "por",
        "para", "como", "más", "pero", "sus", "se", "lo", "su", "ya", "muy",
        "está", "ser", "haber", "todo", "entre", "sobre", "hasta", "desde",
        "donde", "cuando", "porque", "aunque", "mientras", "dios", "señor",
        "espíritu", "de", "que", "mi", "me", "te", "le", "nos", "al", "este",
        "esta", "eso", "aquel",
    };
    private static readonly string[] ScorePor =
    {
        "os", "as", "da", "um", "uma", "é", "são", "em", "e", "ou",
        "com", "por", "para", "como", "mais", "mas", "seus", "suas", "ao",
        "seu", "sua", "já", "muito", "está", "ser", "ter", "todo", "entre",
        "sobre", "até", "desde", "onde", "quando", "porque", "deus", "senhor",
        "espírito", "embora", "enquanto", "de", "que", "me", "te", "lhe", "nos",
        "este", "esta", "isso", "aquele", "vocês",
    };
    private static readonly string[] ScoreIta =
    {
        "il", "lo", "gli", "le", "di", "del", "dello", "della", "un", "una",
        "è", "sono", "e", "o", "con", "per", "come", "più", "piu", "ma",
        "non", "si", "ne", "ci", "vi", "su", "suo", "sua", "già", "gia",
        "molto", "sta", "essere", "avere", "tutto", "tra", "fino", "da",
        "dove", "quando", "perché", "perche", "anche", "mentre", "dio",
        "signore", "spirito", "fede", "che", "dei", "degli", "delle", "nel",
        "nella", "nelle", "sul", "sulla", "dal", "dalla", "allo", "alla", "voi",
        "loro", "questo", "questa", "quello", "quella", "cosa", "tutti", "tutte",
        "appena", "ormai", "davvero", "forse", "invece", "però", "affatto",
        "nulla", "nessuno", "nessuna", "qualcosa",
    };
    private static readonly string[] ScoreNld =
    {
        "de", "het", "een", "en", "of", "zijn", "op", "voor", "van", "aan",
        "te", "dat", "ook", "maar", "niet", "als", "er", "om", "over", "door",
        "naar", "bij", "uit", "tot", "worden", "heeft", "kan", "zal", "nog",
        "al", "zeer", "hier", "daar", "wanneer", "omdat", "hoewel", "tijdens",
        "god", "heere", "geest", "deze", "dit", "welke", "wordt", "waren",
        "hebben", "zullen", "moeten", "kunnen", "willen", "waarom", "terwijl",
        "doordat", "indien", "mits", "tenzij", "noch", "behalve", "binnen",
        "buiten", "boven", "onder", "tussen", "tegen", "zonder", "sinds",
        "vanaf", "zodat", "ondanks", "aangezien", "elders", "overal", "nergens",
        "ergens", "altijd", "nooit", "soms", "vaak", "meestal", "bijna",
        "nauwelijks", "nagenoeg", "voornamelijk", "hoofdzakelijk", "geheel",
        "volledig", "tamelijk", "redelijk",
    };
    private static readonly string[] ScoreEll =
    {
        "και", "ο", "η", "το", "της", "τον", "την", "με", "για", "που",
        "δεν", "θα", "να", "από", "σε", "ως", "ή", "αλλά", "γιατί", "πολύ",
        "εγώ", "αυτός", "αυτή", "θεός", "κύριος", "πνεύμα",
    };
    private static readonly string[] ScoreEng =
    {
        "the", "and", "of", "to", "that", "it", "is", "was", "he", "for",
        "on", "are", "as", "with", "his", "they", "be", "at", "this", "have",
        "from", "or", "had", "by", "not", "what", "all", "were", "we", "when",
        "your", "can", "said", "there", "an", "each", "which", "she", "do",
        "how", "their", "if", "will", "up", "other", "about", "out", "many",
        "then", "them", "these", "so", "some", "her", "would", "make", "like",
        "him", "into", "time", "has", "look", "two", "more", "go", "see",
        "number", "no", "way", "could", "people", "my", "than", "first",
        "been", "who", "its", "now", "find", "long", "down", "day", "did",
        "get", "come", "should", "because", "life", "world", "lord", "god",
    };

    /// <summary>Guesses a text's language from its content and returns a
    /// canonical code ("kor", "deu", "fra", …), or "" when uncertain —
    /// callers then fall back to the universal notation set.</summary>
    public static string DetectLang(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length < 60) return "";
        var sample = text.Length > 120000 ? text[..120000] : text;
        int hangul = 0, kana = 0, han = 0, letters = 0;
        foreach (var c in sample)
        {
            if (char.IsLetter(c)) letters++;
            if (c is >= '가' and <= '힣' or >= 'ㄱ' and <= 'ㅎ' or >= 'ㅏ' and <= 'ㅣ') hangul++;
            else if (c is >= 'ぁ' and <= 'ゖ' or >= 'ァ' and <= 'ヺ') kana++;
            else if (c is >= '一' and <= '鿿') han++;
        }
        if (letters > 0)
        {
            if (hangul * 100 >= letters) return "kor";
            if (kana > 0 && (kana + han) * 20 >= letters) return "jpn";
            if (hangul == 0 && kana == 0 && han * 20 >= letters) return "zho";
        }
        var low = sample.ToLowerInvariant();
        int Score(string[] words)
        {
            var n = 0;
            foreach (var w in words)
                n += Regex.Matches(low,
                    @"(?<!\p{L})" + Regex.Escape(w) + @"(?!\p{L})").Count;
            return n;
        }
        var scores = new (string Lang, int N)[]
        {
            ("deu", Score(ScoreDeu)), ("fra", Score(ScoreFra)), ("spa", Score(ScoreSpa)),
            ("por", Score(ScorePor)), ("ita", Score(ScoreIta)), ("nld", Score(ScoreNld)),
            ("ell", Score(ScoreEll)), ("eng", Score(ScoreEng)),
        };
        var top = scores.OrderByDescending(s => s.N).ToArray();
        return top[0].N >= 8 && top[0].N >= top[1].N + 3 ? top[0].Lang : "";
    }

    private static readonly ConcurrentDictionary<string, Regex> RefRxCache = new();
    private static Regex RefRxFor(LangSpec s) =>
        RefRxCache.GetOrAdd(s.Key, _ => new Regex(BuildRefPattern(s), RegexOptions.Compiled));

    // "Book ch:v", "Book ch:v-v2", "Book ch:v-ch2:v2", "Book ch:v, v2",
    // "Book ch장 v절", "Book ch章v節", German "Book ch,v"
    private static string BuildRefPattern(LangSpec s)
    {
        var conjPre = s.ConjPre;
        var verseV = s.Verse.Length > 0
            ? @"|\s*(?:,\s*|\s+)" + s.Verse + @"\s+(?<v>\d{1,3})(?!\d)" : "";
        var krV = s.Kr
            ? @"|\s*(?:장|章)\s*(?<v>\d{1,3})(?!\d)(?:\s*(?:절|節|节))?" : "";
        var vGroup =
            @"(?:\s*[:：]\s*(?<v>\d{1,3})(?!\d)" +
            @"|\s*,\s*(?<v>\d{1,3})(?!\d)(?!\s*(?:장|章))" +
            @"(?!\s*[,、，/／;；]\s*\d{1,3}(?!\d)(?:\s*[,、，/／;；]\s*\d{1,3}(?!\d))*\s*(?:장|章))" +
            @"|\s*\.\s*(?<v>\d{1,3})(?!\d)" +
            verseV + krV + ")";
        var chList = s.Kr
            ? @"|(?:\s*(?:장|章)(?!\s*\d))?\s*(?<chlist>(?:\s*[,、，/／;；]\s*\d{1,3}(?!\d)\s*(?:장|章)?\s*)+(?:장|章))"
            : "";
        var krChOnly = s.Kr ? @"|\s*(?:장|章)(?!\s*\d)" : "";
        var bis = s.Bis.Length > 0
            ? @"(?:\s+" + s.Bis + @"\s+(?:(?<bisCh>\d{1,3})\s*[,.:：]\s*)?(?<bisV>\d{1,3})(?!\d))?"
            : "";
        var verseMark = s.Verse.Length > 0 ? "|" + s.Verse + @"(?!\s*\d)" : "";
        return
            @"(?<![\p{L}\p{N}])(?<book>" + AliasPattern + @")" +
            @"\s*[.,]?\s*(?<ch>\d{1,3})" +
            @"(?:" + vGroup + chList + krChOnly + @")?" +
            @"(?<tail>(?:\s*[-–—~]\s*(?:(?<ch2>\d{1,3})\s*[:：．]\s*)?(?<v2>\d{1,3})(?!\s*[:：]\s*\d{1,3})(?:\s*(?:절|節|节))?)?" +
            // Verse-list items after , . ; or a conjunction (and/or + language words).
            // Items after ";" or a conjunction must not be "N,M" — that is a
            // German chapter:verse ("; 12,18") handled by RelChCommaRx instead.
            @"(?:(?:\s*[,、，.]\s*(?:" + conjPre + @")?)" +
            @"(?!(?:\d{1,3})[.\s]*(?:" + TailBookPattern + @")(?![\p{L}\p{N}]))\d{1,3}(?!\d)" +
            @"(?!\s*[:：]\s*\d{1,3})(?!\s*(?:장|章))(?:\s*[-–—~]\s*\d{1,3}(?:\s*[:：]\s*\d{1,3})?)?(?:\s*(?:절|節|节))?" +
            @"|\s*;\s*(?:" + conjPre + @")?" +
            @"(?!(?:\d{1,3})[.\s]*(?:" + TailBookPattern + @")(?![\p{L}\p{N}]))\d{1,3}(?!\d)(?!,\d{1,3}(?!\d))" +
            @"(?!\s*[:：]\s*\d{1,3})(?!\s*(?:장|章))(?:\s*[-–—~]\s*\d{1,3}(?:\s*[:：]\s*\d{1,3})?)?(?:\s*(?:절|節|节))?" +
            @"|\s+(?:" + s.ConjSp + @")\s+" +
            @"(?!(?:\d{1,3})[.\s]*(?:" + TailBookPattern + @")(?![\p{L}\p{N}]))\d{1,3}(?!\d)(?!,\d{1,3}(?!\d))" +
            @"(?!\s*[:：]\s*\d{1,3})(?!\s*(?:장|章))(?:\s*[-–—~]\s*\d{1,3}(?:\s*[:：]\s*\d{1,3})?)?(?:\s*(?:절|節|节))?)*)" +
            bis +
            @"(?:\s*(?:절|節|节|vv?\." + verseMark + @"))?";
    }

    // Numeric MySword form: 43.3.16, 40.8.17-19
    private static readonly Regex NumRx = new(
        @"(?<![\p{L}\d.])[bB](\d{1,2})\.(\d{1,3})\.(\d{1,3})(?:\s*[-–—~]\s*(?<vend>\d{1,3}))?(?![\d.])",
        RegexOptions.Compiled);

    // "1 Esdras" / "2 Esdras" (and "1./2. Esdras") are the deuterocanonical
    // books — not Ezra — so a match directly preceded by such a numeral
    // must not be linked.
    private static readonly Regex ApocryphaPrefixRx = new(
        @"(?:^|[^\p{L}\p{N}])[12][\s\p{P}]*$",
        RegexOptions.Compiled);

    // Deuterocanonical book names ending the text right before a ch:v or
    // verse reference ("1 Macc. 5:15", "Tobit 3:1", "Wisdom 1:1"): those
    // numbers belong to the apocryphal book, so relative linking against
    // the context book must be suppressed.
    private static readonly Regex ApocryphaNameRx = new(
        @"(?:^|[^\p{L}\p{N}])(?:(?:[1-4IVX]+[.\s-]*)?Macc(?:abee)?s?|" +
        @"[12][.\s-]*Esdras?|Tobit|Judith|Wisdom(?:\s+of\s+Solomon)?|" +
        @"Sirach|Ecclesiasticus|Baruch)\.?[\d\s:;,.\-–—、，;；]*$",
        RegexOptions.Compiled);

    // Chapter-only references ("1. Mose 1", "Joh 3", "마 5장") carry a high
    // false-positive risk ("is 5.", "Song 2."), so they are linked only when
    // the alias cannot be an ordinary word and the match ends at a hard
    // boundary (punctuation or end of text).
    private static readonly HashSet<string> ChapterOnlyShort = new(StringComparer.OrdinalIgnoreCase)
        { "Mt", "Mk", "Lk", "Jn", "Ps", "Rm" };

    private static readonly HashSet<string> ChapterOnlyBlock = new(StringComparer.OrdinalIgnoreCase)
    {
        "Act", "Acts", "Song", "Songs", "Sos", "Sng", "Canticles", "Canticum",
        "Ap", "Apk",
        "Is", "Am", "Ob", "Ex", "Ge", "So", "St", "Da", "De", "La", "Le", "Lu",
        "Nu", "Ne", "Et", "Es", "Mr", "Ho", "Jb", "Ru", "Ct", "Za", "Ac", "Ag",
        "Rev",
        "At", "Ef", "Ep", "Eb", "Ed", "Ga", "Gb", "Gc", "Gd", "Gl", "Gn", "Gs",
        "Gv", "Hb", "Hc", "Hg", "Hi", "Im", "Jc", "Jd", "Jg", "Sl", "Td", "Tt",
        "Yl", "Zc", "Zp", "Dn", "Dt", "Ec", "Ez", "Fl", "Fm", "Fp", "Cl", "Cnt",
        "Co",
    };

    private static bool ChapterOnlySafeAlias(string alias)
    {
        if (alias.Length == 0) return false;
        if (char.IsDigit(alias[0])) return true;                    // "1 Mose", "2 Cor"
        if (alias[0] >= '가' && alias[0] <= '힣') return true;        // Korean book abbrevs
        if (alias.Length <= 2) return ChapterOnlyShort.Contains(alias);
        return !ChapterOnlyBlock.Contains(alias);
    }

    // Common Korean particles that may follow a chapter-only reference:
    // "2 Kgs 1에서", "3장에", "5장도" etc.
    private static readonly string[] KrParticles =
    {
        "에서", "으로", "로부터", "부터", "까지", "처럼", "보다", "하고",
        "이랑", "랑", "이며", "이고", "이라도", "라도", "이나", "나",
        "은", "는", "이", "가", "을", "를", "의", "에", "도", "만",
        "와", "과", "로", "아", "야",
    };

    private static bool ChapterOnlyOk(string text, Match m, string alias, LangSpec spec)
    {
        if (!ChapterOnlySafeAlias(alias)) return false;
        var j = m.Index + m.Length;
        while (j < text.Length && (text[j] == ' ' || text[j] == '\t')) j++;
        if (j >= text.Length) return true;
        var c = text[j];
        if (char.IsPunctuation(c) || c == '\n') return true;
        var rest = text[j..];
        // "Luke 2 and John 1:13", "Rom 5 or 6" — a following conjunction
        // still marks the chapter number as a reference.
        if (rest.StartsWith("and ", StringComparison.OrdinalIgnoreCase) ||
            rest.StartsWith("or ", StringComparison.OrdinalIgnoreCase) ||
            rest.StartsWith("& ", StringComparison.Ordinal))
            return true;
        if (spec.Kr && c >= '가' && c <= '힣')
        {
            foreach (var p in KrParticles)
                if (rest.StartsWith(p, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    // Bookless chapter:verse resolved against the current book:
    // "3:16", "3：16", "3장 16절", "3章16節", "22장 8-9절" (verse ranges
    // allowed before the closing 절/節, optional range tail after).
    private static readonly ConcurrentDictionary<string, Regex> RelChRxCache = new();
    private static Regex RelChRxFor(LangSpec s) =>
        RelChRxCache.GetOrAdd(s.Key, _ => new Regex(BuildRelChPattern(s), RegexOptions.Compiled));

    private static string BuildRelChPattern(LangSpec s)
    {
        var krAlt = s.Kr
            ? @"|(?<ch2>\d{1,3})\s*(?:장|章)\s*(?<v2>\d{1,3})(?:\s*[-–—~]\s*(?<vend>\d{1,3}))?\s*(?:절|節|节)"
            : "";
        return
            @"(?<![\p{L}\p{N}])(?:(?<ch>\d{1,3})\s*[:：]\s*(?<v>\d{1,3})" + krAlt + @")" +
            @"(?:\s*[-–—~]\s*(?<vend>\d{1,3})(?:\s*(?:절|節|节))?)?" +
            @"(?:\s*[,;、，]\s*(?!(?:\d{1,3})[.\s]*(?:" + TailBookPattern + @")(?![\p{L}\p{N}]))" +
            @"\d{1,3}(?!\d)(?!\s*[:：]\s*\d{1,3})(?!\s*(?:장|章))(?:\s*[-–—~]\s*\d{1,3})?(?:\s*(?:절|節|节))?)*";
    }

    private static readonly ConcurrentDictionary<string, Regex> RelVRxCache = new();
    private static Regex RelVRxFor(LangSpec s) =>
        RelVRxCache.GetOrAdd(s.Key, _ => new Regex(BuildRelVPattern(s), RegexOptions.Compiled));

    private static string BuildRelVPattern(LangSpec s)
    {
        var krV2 = s.Kr
            ? @"|(?<![\p{L}\p{N}])(?<v2>\d{1,3})(?:\s*[-–—~]\s*\d{1,3})?\s*(?:절|節|节)(?!차)"
            : "";
        var verseV4 = s.Verse.Length > 0
            ? @"|(?<![\p{L}\p{N}])" + s.Verse + @"\s*(?<v4>\d{1,3})(?!\d)"
            : "";
        return
            @"(?<![\p{L}\p{N}:：.])[:：]\s*(?<v1>\d{1,3})(?![\p{N}])" + krV2 +
            @"|(?<![\p{L}\p{N}])[Vv]\.?\s*(?<v3>\d{1,3})(?![\p{N}])" + verseV4 +
            // shared tail: "v. 12–16", "v. 11, 12", "16절, 17절", ":16-18"
            @"(?:\s*[-–—~]\s*(?<vend>\d{1,3})(?:\s*(?:절|節|节))?" +
            @"|\s*[,;、，]\s*(?!(?:\d{1,3})[.\s]*(?:" + TailBookPattern + @")(?![\p{L}\p{N}]))" +
            @"\d{1,3}(?!\d)(?!\s*[:：]\s*\d{1,3})(?!\s*(?:장|章))(?:\s*[-–—~]\s*\d{1,3})?(?:\s*(?:절|節|节))?)*";
    }

    // Verse-list item finder: re-scans the tail of a reference match so each
    // listed verse becomes its own anchor ("3:16, 17, 18" → 16/17/18 links).
    // Group iN spans the item core (digits+range+절 suffix) — its Index is the
    // first digit; vN/cN/eN hold verse, range chapter and range end verse.
    private static string BuildRefItemPattern(LangSpec s)
    {
        string Core(string p, bool commaGuard)
        {
            var g = commaGuard ? @"(?!,\d{1,3}(?!\d))" : "";
            return @"(?!(?:\d{1,3})[.\s]*(?:" + TailBookPattern + @")(?![\p{L}\p{N}]))" +
                @"(?<" + p + @"v>\d{1,3})(?!\d)" + g +
                @"(?!\s*[:：]\s*\d{1,3})(?!\s*(?:장|章))" +
                @"(?:\s*[-–—~]\s*(?:(?<" + p + @"c>\d{1,3})\s*[:：．]\s*)?(?<" + p + @"e>\d{1,3}))?" +
                @"(?:\s*(?:절|節|节))?";
        }
        return
            @"(?:\s*[,、，.]\s*(?:" + s.ConjPre + @")?)(?<i1>" + Core("a", false) + @")" +
            @"|(?:\s*;\s*(?:" + s.ConjPre + @")?)(?<i2>" + Core("b", true) + @")" +
            @"|(?:\s+(?:" + s.ConjSp + @")\s+)(?<i3>" + Core("c", true) + @")";
    }

    private static string BuildRelChItemPattern(LangSpec s) =>
        @"(?:\s*[,;、，]\s*)(?<i1>" +
        @"(?!(?:\d{1,3})[.\s]*(?:" + TailBookPattern + @")(?![\p{L}\p{N}]))" +
        @"(?<av>\d{1,3})(?!\d)(?!\s*[:：]\s*\d{1,3})" +
        @"(?:\s*[-–—~]\s*(?<ae>\d{1,3}))?(?:\s*(?:절|節|节))?)";

    private static string BuildRelChCommaItemPattern(LangSpec s) =>
        @"(?:\s*[.,、，]\s*)(?<i1>" +
        @"(?!(?:\d{1,3})[.\s]*(?:" + TailBookPattern + @")(?![\p{L}\p{N}]))" +
        @"(?<av>\d{1,3})(?!\d)(?!,\d{1,3}(?!\d))" +
        @"(?:\s*[-–—~]\s*(?<ae>\d{1,3}))?)";

    private static readonly ConcurrentDictionary<string, Regex> RefItemRxCache = new();
    private static Regex? RefItemRxFor(LangSpec s) =>
        RefItemRxCache.GetOrAdd(s.Key, _ => new Regex(BuildRefItemPattern(s), RegexOptions.Compiled));
    private static readonly ConcurrentDictionary<string, Regex> RelChItemRxCache = new();
    private static Regex RelChItemRxFor(LangSpec s) =>
        RelChItemRxCache.GetOrAdd(s.Key, _ => new Regex(BuildRelChItemPattern(s), RegexOptions.Compiled));
    private static readonly ConcurrentDictionary<string, Regex> RelChCommaItemRxCache = new();
    private static Regex RelChCommaItemRxFor(LangSpec s) =>
        RelChCommaItemRxCache.GetOrAdd(s.Key, _ => new Regex(BuildRelChCommaItemPattern(s), RegexOptions.Compiled));

    private static readonly ConcurrentDictionary<string, Regex> BisStartRxCache = new();
    private static int BisClauseStart(LangSpec s, string text, int from, int to)
    {
        if (s.Bis.Length == 0 || from >= to) return to;
        var rx = BisStartRxCache.GetOrAdd(s.Key,
            _ => new Regex(@"\s+" + s.Bis + @"\s+", RegexOptions.Compiled));
        var m = rx.Match(text, from);
        return m.Success && m.Index < to ? m.Index : to;
    }

    private static List<(int S, int E, int V, int ECh, int EV)> FindItems(
        Regex? rx, string text, int from, int to)
    {
        var list = new List<(int S, int E, int V, int ECh, int EV)>();
        if (rx == null || from >= to) return list;
        foreach (Match im in rx.Matches(text, from))
        {
            if (im.Index >= to) break;
            var prefs = new[] { "a", "b", "c" };
            for (int k = 0; k < 3; k++)
            {
                var core = im.Groups["i" + (k + 1)];
                if (!core.Success) continue;
                var p = prefs[k];
                var vg = im.Groups[p + "v"];
                if (!vg.Success) break;
                var v = int.Parse(vg.Value);
                if (v < 1 || v > 200) break;
                var cg = im.Groups[p + "c"];
                var eg = im.Groups[p + "e"];
                list.Add((core.Index, core.Index + core.Length, v,
                    cg.Success ? int.Parse(cg.Value) : 0,
                    eg.Success ? int.Parse(eg.Value) : 0));
                break;
            }
        }
        return list;
    }

    private static readonly ConcurrentDictionary<string, Regex?> RelChCommaRxCache = new();
    private static Regex? RelChCommaRxFor(LangSpec s) =>
        RelChCommaRxCache.GetOrAdd(s.Key, _ => BuildRelChCommaPattern(s));

    private static Regex? BuildRelChCommaPattern(LangSpec s)
    {
        if (!s.CommaChV) return null;
        var prefixes = @"(?<=[;；(])\s*";
        if (s.CommaPre.Length > 0)
            prefixes += @"|(?<![\p{L}\p{N}])(?:" + s.CommaPre + @")\s+";
        var bis = s.Bis.Length > 0
            ? @"(?:\s+" + s.Bis + @"\s+(?:(?<bisCh>\d{1,3})\s*[,.:：]\s*)?(?<bisV>\d{1,3})(?!\d))?"
            : "";
        return new Regex(
            @"(?:" + prefixes + @")" +
            @"(?<ch>\d{1,3})\s*,\s*(?<v>\d{1,3})(?!\d)" +
            @"(?:\s*[-–—~]\s*(?<vend>\d{1,3}))?" + bis +
            @"(?:\s*[.,、，]\s*" +
            @"(?!(?:\d{1,3})[.\s]*(?:" + TailBookPattern + @")(?![\p{L}\p{N}]))" +
            @"\d{1,3}(?!\d)(?!,\d{1,3}(?!\d))(?:\s*[-–—~]\s*\d{1,3})?)*",
            RegexOptions.Compiled);
    }

    /// <summary>
    /// Scans an HTML fragment, wraps detected Bible references in
    /// &lt;a class="rx" data-ref="…"&gt; and normalizes existing
    /// &lt;a href='b…'&gt; MySword links to the same form. Skips content
    /// inside tags, existing anchors, script and style blocks.
    /// When ctxBook/ctxChapter are given, bookless "ch:v" and verse-only
    /// references resolve against that context.
    /// </summary>
    public static string AutoLink(string html) => LinkHtml(html, false, 0, 0, null);

    /// <summary>AutoLink with a book/chapter context for relative references.</summary>
    public static string AutoLink(string html, int ctxBook, int ctxChapter, string? lang = null) =>
        LinkHtml(html, false, ctxBook, ctxChapter, lang);

    /// <summary>
    /// Like AutoLink, but emits permanent MySword links
    /// (&lt;a href='bB.C.V'&gt;) for writing back into module data.
    /// Existing links are left untouched.
    /// </summary>
    public static string InsertRefLinks(string html) => LinkHtml(html, true, 0, 0, null);

    /// <summary>InsertRefLinks with a book/chapter context for relative references.</summary>
    public static string InsertRefLinks(string html, int ctxBook, int ctxChapter, string? lang = null) =>
        LinkHtml(html, true, ctxBook, ctxChapter, lang);

    private static string LinkHtml(string html, bool permanent, int ctxBook, int ctxChapter, string? lang)
    {
        if (string.IsNullOrEmpty(html) ||
            html.IndexOfAny(new[] { ':', '.', ',', '장', '章', '절', '節', '节',
                '0', '1', '2', '3', '4', '5', '6', '7', '8', '9' }) < 0)
            return html;
        if (!permanent) { html = NormalizeBLinks(html); html = NormalizeSLinks(html); }
        var spec = SpecFor(lang);
        var sb = new StringBuilder(html.Length + 256);
        var i = 0; var n = html.Length;
        var inAnchor = 0; var skipTag = false;
        void EmitText(string t)
        {
            if (inAnchor > 0 || skipTag) sb.Append(t);
            else AppendLinked(sb, t, permanent, ctxBook, ctxChapter, spec);
        }
        while (i < n)
        {
            var lt = html.IndexOf('<', i);
            if (lt < 0) { EmitText(html[i..]); break; }
            if (lt > i) EmitText(html[i..lt]);
            var gt = html.IndexOf('>', lt + 1);
            if (gt < 0) { sb.Append(html[lt..]); break; }
            var tag = html[lt..(gt + 1)];
            var low = tag.ToLowerInvariant();
            if (low.StartsWith("<script") || low.StartsWith("<style")) skipTag = true;
            else if (low.StartsWith("</script") || low.StartsWith("</style")) skipTag = false;
            else if (!skipTag)
            {
                if (low.StartsWith("<a ") || low == "<a>") inAnchor++;
                else if (low.StartsWith("</a")) inAnchor = Math.Max(0, inAnchor - 1);
            }
            sb.Append(tag);
            i = gt + 1;
        }
        return sb.ToString();
    }

    private static void AppendLinked(StringBuilder sb, string text, bool permanent,
        int ctxBook, int ctxChapter, LangSpec spec)
    {
        if (text.Length == 0) return;
        var refRx = RefRxFor(spec);
        var hits = new List<(int S, int E, string Disp, int Book, int Ch, int V, int ECh, int EV)>();
        var named = new List<(int S, int E, string Disp, int Book, int Ch, int V, int ECh, int EV)>();
        foreach (Match m in refRx.Matches(text))
        {
            var bookName = m.Groups["book"].Value;
            if ((bookName.Equals("Esdras", StringComparison.OrdinalIgnoreCase) ||
                 bookName.Equals("Esdra", StringComparison.OrdinalIgnoreCase)) &&
                ApocryphaPrefixRx.IsMatch(text[..m.Index]))
                continue;
            var book = LookupBook(bookName);
            var ch = int.Parse(m.Groups["ch"].Value);
            var vg = m.Groups["v"];
            var hasVerse = vg.Success;
            var v = hasVerse ? int.Parse(vg.Value) : 0;
            if (book <= 0 || ch < 1 || ch > 200 || (hasVerse && (v < 1 || v > 200)))
                continue;
            if (!hasVerse && !ChapterOnlyOk(text, m, bookName, spec)) continue;
            var eCh = m.Groups["ch2"].Success ? int.Parse(m.Groups["ch2"].Value) : 0;
            var eV = m.Groups["v2"].Success ? int.Parse(m.Groups["v2"].Value) : 0;
            if (m.Groups["bisV"].Success)
            {
                eV = int.Parse(m.Groups["bisV"].Value);
                if (m.Groups["bisCh"].Success) eCh = int.Parse(m.Groups["bisCh"].Value);
            }
            // Verse-list items (", 17", ".29", " und 18") become separate
            // anchors so every listed verse is reachable.
            if (hasVerse && !m.Groups["chlist"].Success)
            {
                var coreEnd = m.Groups["v"].Index + m.Groups["v"].Length;
                if (m.Groups["v2"].Success)
                    coreEnd = Math.Max(coreEnd, m.Groups["v2"].Index + m.Groups["v2"].Length);
                var scanEnd = BisClauseStart(spec, text, coreEnd, m.Index + m.Length);
                var items = FindItems(RefItemRxFor(spec), text, coreEnd, scanEnd);
                if (items.Count > 0)
                {
                    hits.Add((m.Index, coreEnd, text[m.Index..coreEnd], book, ch, v, eCh, eV));
                    named.Add(hits[^1]);
                    foreach (var it in items)
                        hits.Add((it.S, it.E, text[it.S..it.E], book, ch, it.V, it.ECh, it.EV));
                    continue;
                }
            }
            hits.Add((m.Index, m.Index + m.Length, m.Value, book, ch, v, eCh, eV));
            named.Add(hits[^1]);
        }
        foreach (Match m in NumRx.Matches(text))
        {
            var book = int.Parse(m.Groups[1].Value);
            var ch = int.Parse(m.Groups[2].Value);
            var v = int.Parse(m.Groups[3].Value);
            if (book is < 1 or > 66 || ch < 1 || ch > 200 || v < 1 || v > 200) continue;
            var s0 = m.Index + 1; // skip the 'b'/'B' prefix
            var disp = m.Value[1..];
            var eV = m.Groups["vend"].Success ? int.Parse(m.Groups["vend"].Value) : 0;
            hits.Add((s0, m.Index + m.Length, disp, book, ch, v, 0, eV));
            named.Add(hits[^1]);
        }
        // Bookless references resolve against the book of the nearest
        // preceding named reference in the same text ("창세기 4:16,
        // 5:21" → Gen 5:21), then a bare book-name mention ("Jesaja
        // (46,9-11)"), then the page context.
        List<Match>? titleBookMatches = null;
        int BookNameBefore(int pos)
        {
            if (titleBookMatches == null)
            {
                var mc = TitleBookRx.Matches(text);
                titleBookMatches = new List<Match>(mc.Count);
                foreach (Match m in mc) titleBookMatches.Add(m);
            }
            var b = 0;
            foreach (var m in titleBookMatches)
            {
                if (m.Index >= pos) break;
                var bb = LookupBook(m.Groups["book"].Value);
                if (bb > 0) b = bb;
            }
            return b;
        }
        (int Book, int Ch) CtxBefore(int pos)
        {
            for (int k = named.Count - 1; k >= 0; k--)
                if (named[k].E <= pos) return (named[k].Book, named[k].Ch);
            var bn = BookNameBefore(pos);
            return bn > 0 ? (bn, ctxChapter) : (ctxBook, ctxChapter);
        }
        foreach (Match m in RelChRxFor(spec).Matches(text))
        {
            var (b, _) = CtxBefore(m.Index);
            if (b is < 1 or > 66) continue;
            var chG = m.Groups["ch"].Success ? m.Groups["ch"] : m.Groups["ch2"];
            var vG = m.Groups["v"].Success ? m.Groups["v"] : m.Groups["v2"];
            var ch = int.Parse(chG.Value);
            var v = int.Parse(vG.Value);
            if (ch < 1 || ch > 200 || v < 1 || v > 200) continue;
            if (ApocryphaNameRx.IsMatch(text[..m.Index])) continue;
            var eV = m.Groups["vend"].Success ? int.Parse(m.Groups["vend"].Value) : 0;
            var scanFrom = vG.Index + vG.Length;
            if (m.Groups["vend"].Success)
                scanFrom = Math.Max(scanFrom, m.Groups["vend"].Index + m.Groups["vend"].Length);
            var relItems = FindItems(RelChItemRxFor(spec), text, scanFrom, m.Index + m.Length);
            if (relItems.Count > 0)
            {
                hits.Add((m.Index, scanFrom, text[m.Index..scanFrom], b, ch, v, 0, eV));
                foreach (var it in relItems)
                    hits.Add((it.S, it.E, text[it.S..it.E], b, ch, it.V, it.ECh, it.EV));
                continue;
            }
            hits.Add((m.Index, m.Index + m.Length, m.Value, b, ch, v, 0, eV));
        }
        // German bookless "ch,v" ("; 12,18", "und 3,14", "(46,9-11)").
        var relChCommaRx = RelChCommaRxFor(spec);
        if (relChCommaRx != null)
        foreach (Match m in relChCommaRx.Matches(text))
        {
            var (b, _) = CtxBefore(m.Index);
            if (b is < 1 or > 66) continue;
            var ch = int.Parse(m.Groups["ch"].Value);
            var v = int.Parse(m.Groups["v"].Value);
            if (ch < 1 || ch > 200 || v < 1 || v > 200) continue;
            if (ApocryphaNameRx.IsMatch(text[..m.Index])) continue;
            var sAdj = m.Groups["ch"].Index;
            var eAdj = m.Index + m.Length;
            var eV = m.Groups["vend"].Success ? int.Parse(m.Groups["vend"].Value) : 0;
            var eCh = 0;
            if (m.Groups["bisV"].Success)
            {
                eV = int.Parse(m.Groups["bisV"].Value);
                if (m.Groups["bisCh"].Success) eCh = int.Parse(m.Groups["bisCh"].Value);
            }
            var scanFrom = m.Groups["v"].Index + m.Groups["v"].Length;
            if (m.Groups["vend"].Success)
                scanFrom = Math.Max(scanFrom, m.Groups["vend"].Index + m.Groups["vend"].Length);
            if (m.Groups["bisV"].Success)
                scanFrom = Math.Max(scanFrom, m.Groups["bisV"].Index + m.Groups["bisV"].Length);
            var commaItems = FindItems(RelChCommaItemRxFor(spec), text, scanFrom, eAdj);
            if (commaItems.Count > 0)
            {
                hits.Add((sAdj, scanFrom, text[sAdj..scanFrom], b, ch, v, eCh, eV));
                foreach (var it in commaItems)
                    hits.Add((it.S, it.E, text[it.S..it.E], b, ch, it.V, it.ECh, it.EV));
                continue;
            }
            hits.Add((sAdj, eAdj, text[sAdj..eAdj], b, ch, v, eCh, eV));
        }
        // Verse-only references need a book+chapter context: the chapter
        // of the nearest preceding named reference, else the page context.
        _ = BookNameBefore(int.MaxValue); // populate titleBookMatches for the gate
        if (ctxBook is >= 1 and <= 66 || hits.Count > 0 ||
            (titleBookMatches?.Count ?? 0) > 0)
        {
            foreach (Match m in RelVRxFor(spec).Matches(text))
            {
                var (b, c) = CtxBefore(m.Index);
                if (b is < 1 or > 66 || c < 1) continue;
                var vG = m.Groups["v1"].Success ? m.Groups["v1"]
                    : m.Groups["v2"].Success ? m.Groups["v2"]
                    : m.Groups["v3"].Success ? m.Groups["v3"] : m.Groups["v4"];
                var v = int.Parse(vG.Value);
                if (v < 1 || v > 200) continue;
                if (ApocryphaNameRx.IsMatch(text[..m.Index])) continue;
                var eV = m.Groups["vend"].Success ? int.Parse(m.Groups["vend"].Value) : 0;
                hits.Add((m.Index, m.Index + m.Length, m.Value, b, c, v, 0, eV));
            }
        }
        if (hits.Count == 0) { sb.Append(text); return; }
        hits.Sort((a, b) => a.S.CompareTo(b.S));
        var pos = 0; var lastEnd = -1;
        foreach (var h in hits)
        {
            if (h.S < lastEnd) continue; // skip overlaps
            sb.Append(text, pos, h.S - pos);
            if (permanent)
            {
                sb.Append("<a href='b").Append(h.Book).Append('.').Append(h.Ch);
                if (h.V > 0) sb.Append('.').Append(h.V);
                AppendRangeEnd(sb, h);
                sb.Append("'>").Append(h.Disp).Append("</a>");
            }
            else
            {
                sb.Append("<a class=\"rx\" data-ref=\"").Append(h.Book).Append('.')
                  .Append(h.Ch);
                if (h.V > 0) sb.Append('.').Append(h.V);
                AppendRangeEnd(sb, h);
                sb.Append("\">").Append(h.Disp).Append("</a>");
            }
            pos = h.E; lastEnd = h.E;
        }
        sb.Append(text, pos, text.Length - pos);
    }

    /// <summary>Appends the dash range end to a reference target:
    /// "Mark 10:2–12" → "41.10.2-12", "Gen 1:1-2:3" → "1.1.1-2.3".</summary>
    private static void AppendRangeEnd(StringBuilder sb,
        (int S, int E, string Disp, int Book, int Ch, int V, int ECh, int EV) h)
    {
        if (h.V <= 0 || h.EV <= 0) return;
        sb.Append('-');
        if (h.ECh > 0 && h.ECh != h.Ch) sb.Append(h.ECh).Append('.');
        sb.Append(h.EV);
    }

    private static int LookupBook(string name) =>
        Aliases.TryGetValue(name, out var b) ? b : 0;

    // Book name anywhere in free text (e.g. a journal entry title).
    private static readonly Regex TitleBookRx = new(
        @"(?<![\p{L}\p{N}])(?<book>" + AliasPattern + @")(?![\p{L}\p{N}])",
        RegexOptions.Compiled);

    private static readonly Regex TitleChapterRx = new(
        @"(?<![\d.])(\d{1,3})(?![\d])", RegexOptions.Compiled);

    /// <summary>Extracts a (book, chapter) context from free text such as a
    /// journal/book-module entry title ("Matthew / Matthew 1",
    /// "요한계시록 22"). Uses the rightmost book mention and the first
    /// standalone number after it as the chapter. (0,0) when no book found.</summary>
    public static (int Book, int Chapter) ContextFromTitle(string? text)
    {
        if (string.IsNullOrEmpty(text)) return (0, 0);
        Match? last = null;
        foreach (Match m in TitleBookRx.Matches(text)) last = m;
        if (last == null) return (0, 0);
        var book = LookupBook(last.Groups["book"].Value);
        if (book < 1) return (0, 0);
        var cm = TitleChapterRx.Match(text, last.Index + last.Length);
        var ch = cm.Success ? int.Parse(cm.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        return (book, ch);
    }

    /// <summary>Rewrites &lt;a href='bREF'&gt; / &lt;a href='#bREF'&gt;
    /// MySword links to &lt;a class="rx" data-ref="REF"&gt;.</summary>
    private static readonly Regex BLinkRx = new(
        @"<a\b[^>]*?href\s*=\s*(['""])#?b([^'""]*)\1[^>]*>([\s\S]*?)</a>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static string NormalizeBLinks(string html)
    {
        return BLinkRx.Replace(html, m =>
            "<a class=\"rx\" data-ref=\"" +
            System.Net.WebUtility.HtmlEncode(m.Groups[2].Value.Trim()) +
            "\">" + m.Groups[3].Value + "</a>");
    }

    /// <summary>Rewrites &lt;a href='#sH1234'&gt; / &lt;a href='sG56'&gt;
    /// Strong links to &lt;a class="strong" data-num="H1234"&gt;.</summary>
    private static readonly Regex SLinkRx = new(
        @"<a\b[^>]*?href\s*=\s*(['""])#?s([HG]\d+)\1[^>]*>([\s\S]*?)</a>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static string NormalizeSLinks(string html)
    {
        return SLinkRx.Replace(html, m =>
            "<a class=\"strong\" data-num=\"" +
            m.Groups[2].Value.ToUpperInvariant() +
            "\">" + m.Groups[3].Value + "</a>");
    }

    /// <summary>
    /// Removes permanent MySword scripture links (&lt;a href='b…'&gt;) and
    /// internet Bible links (&lt;a href='http(s)…'&gt; to Bible sites, or
    /// whose text is itself a scripture reference), keeping the inner text.
    /// Other links are untouched.
    /// </summary>
    public static string RemoveRefLinks(string html)
    {
        if (string.IsNullOrEmpty(html) ||
            html.IndexOf("href", StringComparison.OrdinalIgnoreCase) < 0)
            return html;
        html = BLinkRx.Replace(html, m => m.Groups[3].Value);
        html = MarkedRefLinkRx.Replace(html, m => m.Groups[1].Value);
        return ExtBibleLinkRx.Replace(html, m =>
            IsInternetBibleLink(m.Groups[2].Value, m.Groups[3].Value)
                ? m.Groups[3].Value : m.Value);
    }

    // Anchors explicitly marked as Bible references regardless of scheme:
    // class*="rtBibleRef"/"bible-ref" or data-purpose="bible-reference"
    // (e.g. <a class="rtBibleRef" href="https://biblia.com/…">1 Macc 1:54</a>).
    private static readonly Regex MarkedRefLinkRx = new(
        @"<a\b[^>]*(?:rtBibleRef|bible-ref|bible-reference)[^>]*>([\s\S]*?)</a>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // <a ... href='http(s)://…'>inner</a>
    private static readonly Regex ExtBibleLinkRx = new(
        @"<a\b[^>]*?href\s*=\s*(['""])(https?://[^'""]*)\1[^>]*>([\s\S]*?)</a>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>True when an http(s) link points at a Bible site or its text
    /// is a parseable scripture reference — i.e. an "internet Bible link".</summary>
    private static bool IsInternetBibleLink(string href, string innerHtml)
    {
        var host = href;
        var si = host.IndexOf("://", StringComparison.Ordinal);
        if (si >= 0) host = host[(si + 3)..];
        var sl = host.IndexOfAny(new[] { '/', '?', '#' });
        if (sl >= 0) host = host[..sl];
        host = host.ToLowerInvariant();
        if (host.StartsWith("www.")) host = host[4..];
        // openscriptures.org hosts only Bible text, so any link there counts.
        // Other Bible-ish hosts (openbible.info, biblegateway, …) are judged
        // by the link text instead — place-name links must be preserved.
        if (host == "openscriptures.org" || host.EndsWith(".openscriptures.org"))
            return true;
        var text = Regex.Replace(innerHtml, "<[^>]+>", "");
        text = System.Net.WebUtility.HtmlDecode(text).Trim();
        return text.Length is > 0 and <= 120 && TextHasScriptureRef(text);
    }

    /// <summary>True when the text contains a parseable scripture reference
    /// (with verse, or a safe chapter-only form).</summary>
    private static bool TextHasScriptureRef(string text)
    {
        foreach (Match m in RefRxFor(SpecUnd).Matches(text))
        {
            if (m.Groups["v"].Success ||
                ChapterOnlyOk(text, m, m.Groups["book"].Value, SpecUnd))
                return true;
        }
        return NumRx.IsMatch(text);
    }

    // <a ... href='#?bB.C.V' ...>inner</a> with the prefix/rest of the tag captured
    private static readonly Regex BLinkFullRx = new(
        @"(<a\b[^>]*?href\s*=\s*)(['""])#?b([^'""]*)(\2)([^>]*>)([\s\S]*?)</a>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// Checks every permanent scripture link whose inner text is itself a
    /// parseable reference; when the displayed reference disagrees with the
    /// href target, the href is rewritten to match the text.
    /// Returns the new HTML and the number of corrected links.
    /// </summary>
    public static (string Html, int Fixed) FixRefLinks(string html)
    {
        var fixedCount = 0;
        if (string.IsNullOrEmpty(html) ||
            html.IndexOf("href", StringComparison.OrdinalIgnoreCase) < 0)
            return (html, 0);
        var result = BLinkFullRx.Replace(html, m =>
        {
            var hp = m.Groups[3].Value.Trim().Split('.');
            if (hp.Length < 3) return m.Value;
            var vs = hp[2];
            var dash = vs.IndexOfAny(new[] { '-', '–', '—', '~' });
            if (dash >= 0) vs = vs[..dash];
            if (!int.TryParse(hp[0], out var hb) || hb < 1 || hb > 66 ||
                !int.TryParse(hp[1], out var hc) || hc < 1 ||
                !int.TryParse(vs, out var hv))
                return m.Value;
            var inner = Regex.Replace(m.Groups[6].Value, "<[^>]+>", "");
            inner = System.Net.WebUtility.HtmlDecode(inner).Trim();
            if (!TryParseFullRef(inner, out var tb, out var tc, out var tv) ||
                tb <= 0) return m.Value;
            if (tb == hb && tc == hc && (tv == 0 || tv == hv)) return m.Value;
            fixedCount++;
            var nv = tv > 0 ? tv : 1;
            return m.Groups[1].Value + m.Groups[2].Value + "b" + tb + "." + tc + "." + nv +
                   m.Groups[4].Value + m.Groups[5].Value + m.Groups[6].Value + "</a>";
        });
        return (result, fixedCount);
    }

    /// <summary>Parses a whole-string reference incl. verse. The remainder
    /// after the match may only be punctuation/whitespace.</summary>
    private static bool TryParseFullRef(string s, out int book, out int chapter, out int verse)
    {
        book = 0; chapter = 0; verse = 0;
        if (s.Length == 0) return false;
        var nm = NumOnlyRx.Match(s);
        if (nm.Success)
        {
            var rest = s[nm.Length..];
            if (!OnlyPunct(rest)) return false;
            book = int.Parse(nm.Groups[1].Value);
            chapter = int.Parse(nm.Groups[2].Value);
            verse = nm.Groups[3].Success ? int.Parse(nm.Groups[3].Value) : 0;
            return book is >= 1 and <= 66 && chapter >= 1;
        }
        var t = RefRxFor(SpecUnd).Match(s);
        if (!t.Success || t.Index != 0) return false;
        if (!OnlyPunct(s[t.Length..])) return false;
        book = LookupBook(t.Groups["book"].Value);
        if (book <= 0) return false;
        chapter = int.Parse(t.Groups["ch"].Value);
        verse = t.Groups["v"].Success ? int.Parse(t.Groups["v"].Value) : 0;
        return chapter >= 1 && verse >= 0;
    }

    private static bool OnlyPunct(string s)
    {
        foreach (var c in s)
            if (!char.IsWhiteSpace(c) && !char.IsPunctuation(c)) return false;
        return true;
    }

    /// <summary>Parses a reference into book, chapter and verse.
    /// Accepts "43.3.16", "#b43.3.16-18", "John 3:16", "Ps 23".
    /// Verse is 0 when the reference has no verse part.</summary>
    public static bool TryParseRefVerse(string? s, out int book, out int chapter, out int verse)
    {
        book = 0; chapter = 0; verse = 0;
        if (string.IsNullOrWhiteSpace(s)) return false;
        s = s.Trim();
        if (s.StartsWith('#')) s = s[1..].TrimStart();
        var m = NumOnlyRx.Match(s);
        if (m.Success)
        {
            book = int.Parse(m.Groups[1].Value);
            chapter = int.Parse(m.Groups[2].Value);
            verse = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0;
            return book is >= 1 and <= 66 && chapter >= 1;
        }
        if (s.Length > 1 && (s[0] == 'b' || s[0] == 'B') && char.IsLetter(s[1]))
            s = s[1..];
        var t = RefRxFor(SpecUnd).Match(s);
        if (t.Success && t.Index == 0)
        {
            var b = LookupBook(t.Groups["book"].Value);
            var c = int.Parse(t.Groups["ch"].Value);
            if (b > 0 && c >= 1)
            {
                book = b; chapter = c;
                verse = t.Groups["v"].Success ? int.Parse(t.Groups["v"].Value) : 0;
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Parses a reference string into (book, chapter). Accepts numeric
    /// "43.3.16", "43.3.16-18", and text forms "John 3:16", "요 3:16",
    /// "创世记 1:1", "1Joh 3:16". Returns false when unparseable.
    /// </summary>
    public static bool TryParseRef(string? s, out int book, out int chapter)
    {
        book = 0; chapter = 0;
        if (string.IsNullOrWhiteSpace(s)) return false;
        s = s.Trim();
        if (s.StartsWith('#')) s = s[1..].TrimStart();
        var m = NumOnlyRx.Match(s);
        if (m.Success)
        {
            book = int.Parse(m.Groups[1].Value);
            chapter = int.Parse(m.Groups[2].Value);
            return book is >= 1 and <= 66 && chapter >= 1;
        }
        if (s.Length > 1 && (s[0] == 'b' || s[0] == 'B') && char.IsLetter(s[1]))
            s = s[1..];
        var t = RefRxFor(SpecUnd).Match(s);
        if (t.Success && t.Index == 0)
        {
            var b = LookupBook(t.Groups["book"].Value);
            var c = int.Parse(t.Groups["ch"].Value);
            if (b > 0 && c >= 1) { book = b; chapter = c; return true; }
        }
        return false;
    }

    private static readonly Regex NumOnlyRx = new(
        @"^\s*[bB]?\s*(\d{1,2})\.(\d{1,3})(?:\.(\d{1,3}))?", RegexOptions.Compiled);
}
