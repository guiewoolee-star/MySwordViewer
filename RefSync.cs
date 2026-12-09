using System.Text;
using System.Text.RegularExpressions;

namespace MySwordViewer;

/// <summary>
/// Detects scripture references (e.g. "창 1:1-31", "Gen_1:1 to Gen_2:3", "히 11:3",
/// "創世記1章1節", "创1:1-2:3") inside commentary header text and resolves them
/// to book/chapter/verse ranges. Supports Korean, English, Japanese and
/// Chinese (simplified/traditional) book names.
/// </summary>
public static class RefSync
{
    private static readonly Dictionary<string, int> AliasMap = BuildMap();

    private static Dictionary<int, string[]> Aliases()
    {
        var d = new Dictionary<int, List<string>>();
        void Add(int b, params string[] names)
        {
            if (!d.TryGetValue(b, out var l)) d[b] = l = new List<string>();
            foreach (var n in names) l.Add(Norm(n));
        }

        // OT
        Add(1,  "Gen", "Ge", "Genesis", "창", "창세기", "創", "創世", "創世記", "创", "创世记", "創世记");
        Add(2,  "Exod", "Exo", "Ex", "Exodus", "출", "출애굽기", "出エ", "出エジプト記", "出", "出埃及记", "出埃及記");
        Add(3,  "Lev", "Le", "Leviticus", "레", "레위기", "レビ", "レビ記", "利", "利未记", "利未記");
        Add(4,  "Num", "Nu", "Numbers", "민", "민수기", "民数", "民数記", "民", "民数记", "民數記");
        Add(5,  "Deut", "Deu", "Dt", "Deuteronomy", "신", "신명기", "申命", "申命記", "申", "申命记", "申命記");
        Add(6,  "Josh", "Jos", "Joshua", "수", "여호수아", "ヨシュ", "ヨシュア記", "書", "约书亚记", "約書亞記");
        Add(7,  "Judg", "Jdg", "Judges", "삿", "사사기", "士師", "士師記", "士", "士师记", "士師記");
        Add(8,  "Ruth", "Ru", "Rut", "룻", "룻기", "ルツ", "ルツ記", "得", "路得记", "路得記");
        Add(9,  "1Sam", "1Sa", "Sam1", "1 Samuel", "삼상", "사무엘상", "サ上", "サム上", "撒上", "撒母耳记上", "撒母耳記上");
        Add(10, "2Sam", "2Sa", "Sam2", "2 Samuel", "삼하", "사무엘하", "サ下", "サム下", "撒下", "撒母耳记下", "撒母耳記下");
        Add(11, "1Kgs", "1Ki", "Kgs1", "1 Kings", "왕상", "열왕기상", "王上", "列上", "列王紀上", "列王纪上");
        Add(12, "2Kgs", "2Ki", "Kgs2", "2 Kings", "왕하", "열왕기하", "王下", "列下", "列王紀下", "列王纪下");
        Add(13, "1Chr", "1Ch", "Chr1", "1 Chronicles", "대상상", "歴上", "代上", "歷代志上", "历代志上");
        Add(14, "2Chr", "2Ch", "Chr2", "2 Chronicles", "대상하", "역대하", "歴下", "代下", "歷代志下", "历代志下");
        Add(15, "Ezra", "Ezr", "에스라", "エズ", "エズラ記", "拉", "以斯拉记", "以斯拉記");
        Add(16, "Neh", "Ne", "Nehemiah", "느", "느헤미야", "ネヘ", "ネヘミヤ記", "尼", "尼希米记", "尼希米記");
        Add(17, "Esth", "Est", "Es", "Esther", "에스더", "에", "エス", "エステル記", "斯", "以斯帖记", "以斯帖記");
        Add(18, "Job", "욥", "ヨブ", "ヨブ記", "伯", "约伯记", "約伯記");
        Add(19, "Psa", "Ps", "Psm", "Psalms", "시", "시편", "詩篇", "詩", "诗篇", "詩篇");
        Add(20, "Prov", "Pro", "Pr", "Proverbs", "잠", "잠언", "箴言", "箴", "箴言");
        Add(21, "Eccl", "Ecc", "Ec", "Ecclesiastes", "전", "전도서", "伝道", "伝道の書", "傳道書", "传道书");
        Add(22, "Song", "Sol", "SongofSongs", "SongofSolomon", "아가", "아", "雅歌", "雅", "雅歌");
        Add(23, "Isa", "Is", "Isaiah", "사", "이사야", "イザ", "イザヤ書", "赛", "以赛亚书", "以賽亞書");
        Add(24, "Jer", "Jeremiah", "렘", "예레미야", "エレ", "エレミヤ書", "耶", "耶利米书", "耶利米書");
        Add(25, "Lam", "Lamentations", "애가", "애", "哀歌", "哀", "耶利米哀歌", "耶利米哀歌");
        Add(26, "Ezek", "Eze", "Ezekiel", "겔", "에스겔", "エゼ", "エゼキエル書", "结", "以西结书", "以西結書");
        Add(27, "Dan", "Daniel", "단", "다니엘", "ダニ", "ダニエル書", "但", "但以理书", "但以理書");
        Add(28, "Hos", "Hosea", "호", "호세아", "ホセ", "ホセア書", "何", "何西阿书", "何西阿書");
        Add(29, "Joel", "Joe", "욜", "요엘", "ヨエ", "ヨエル書", "珥", "约珥书", "約珥書");
        Add(30, "Amos", "Am", "아모스", "アモ", "アモス書", "摩", "阿摩司书", "阿摩司書");
        Add(31, "Obad", "Ob", "Obadiah", "옵", "오바댜", "オバ", "オバデヤ書", "俄", "俄巴底亚书", "俄巴底亞書");
        Add(32, "Jonah", "Jon", "욘", "요나", "ヨナ", "ヨナ書", "拿", "约拿书", "約拿書");
        Add(33, "Mic", "Micah", "미", "미가", "ミカ", "ミカ書", "弥", "弥迦书", "彌迦書");
        Add(34, "Nah", "Na", "Nahum", "나", "나훔", "ナホ", "ナホム書", "鸿", "那鸿书", "鴻", "那鴻書");
        Add(35, "Hab", "Habakkuk", "합", "하박국", "ハバ", "ハバクク書", "哈", "哈巴谷书", "哈巴谷書");
        Add(36, "Zeph", "Zep", "Zephaniah", "습", "스바냐", "ゼパ", "ゼファ", "ゼパニヤ書", "番", "西番雅书", "西番雅書");
        Add(37, "Hag", "Haggai", "학", "학개", "ハガ", "ハガイ書", "该", "哈该书", "該", "哈該書");
        Add(38, "Zech", "Zec", "Zechariah", "슥", "스가랴", "ゼカ", "ゼカリヤ書", "亚", "撒迦利亚书", "撒迦利亞書", "亞");
        Add(39, "Mal", "Malachi", "말", "말라기", "マラ", "マラキ書", "玛", "玛拉基书", "瑪拉基書", "瑪");
        // NT (40..66)
        Add(40, "Matt", "Mat", "Mt", "Matthew", "마", "마태복음", "마태", "マタ", "マタイ", "太", "马太福音", "馬太福音");
        Add(41, "Mark", "Mk", "Mrk", "Mar", "마가", "마가복음", "マコ", "マルコ", "可", "马可福音", "馬可福音");
        Add(42, "Luke", "Lk", "Luk", "눅", "누가복음", "ルカ", "路", "路加福音", "路加福音");
        Add(43, "John", "Jn", "Jhn", "Joh", "요", "요한복음", "ヨハ", "ヨハネ", "約", "约翰福音", "約翰福音");
        Add(44, "Acts", "Act", "행", "사도행전", "使徒", "徒", "使徒行传", "使徒行傳", "使徒行伝");
        Add(45, "Rom", "Ro", "Romans", "롬", "로마서", "ロマ", "羅", "罗马书", "羅馬書");
        Add(46, "1Cor", "1Co", "Cor1", "1 Corinthians", "고전", "고린도전서", "1コリ", "林前", "林前");
        Add(47, "2Cor", "2Co", "Cor2", "2 Corinthians", "고후", "고린도후서", "2コリ", "林后", "林後");
        Add(48, "Gal", "Ga", "Galatians", "갈", "갈라디아서", "ガラ", "加", "加拉太书", "加拉太書");
        Add(49, "Eph", "Ephesians", "Ep", "엡", "에베소서", "エペ", "弗", "以弗所书", "以弗所書");
        Add(50, "Phil", "Php", "Philippians", "빌", "빌립보서", "ピリ", "腓", "腓立比书", "腓立比書");
        Add(51, "Col", "Colossians", "골", "골로새서", "コロ", "西", "歌罗西书", "歌羅西書");
        Add(52, "1Thess", "1Th", "Thess1", "1 Thessalonians", "살전", "데살로니가전서", "1テサ", "帖前", "帖前");
        Add(53, "2Thess", "2Th", "Thess2", "2 Thessalonians", "살후", "데살로니가후서", "2テサ", "帖后", "帖後");
        Add(54, "1Tim", "1Ti", "Tim1", "1 Timothy", "딤전", "디모데전서", "1テモ", "提前", "提前");
        Add(55, "2Tim", "2Ti", "Tim2", "2 Timothy", "딤후", "디모데후서", "2テモ", "后提", "後提");
        Add(56, "Titus", "Tit", "딛", "디도서", "テト", "多", "提多书", "提多書");
        Add(57, "Phlm", "Phm", "Philemon", "몬", "빌레몬서", "ピレ", "门", "腓利门书", "腓利門書");
        Add(58, "Heb", "Hebrews", "히", "히브리서", "ヘブ", "来", "希伯来书", "希伯來書");
        Add(59, "Jas", "James", "Jam", "약", "야고보서", "新ヤコ", "雅", "雅各书", "雅各書");
        Add(60, "1Pet", "1Pe", "Pet1", "1 Peter", "벧전", "베드로전서", "1ペテ", "彼前", "彼前");
        Add(61, "2Pet", "2Pe", "Pet2", "2 Peter", "벧후", "베드로후서", "2ペテ", "彼后", "彼後");
        Add(62, "1John", "1Jo", "John1", "1John", "요일", "요한1서", "1ヨハ", "约一", "約一");
        Add(63, "2John", "2Jo", "John2", "2John", "요일2", "요한2서", "2ヨハ", "约二", "約二");
        Add(64, "3John", "3Jo", "John3", "3John", "요일3", "요한3서", "3ヨハ", "约三", "約三");
        Add(65, "Jude", "Jud", "유", "유다서", "ユダ", "犹", "犹大书", "猶大書");
        Add(66, "Rev", "Revelation", "Re", "계", "요한계시록", "계시록", "黙示", "启", "启示录", "啟示錄");

        // ---- European languages ----
        // German
        Add(1,  "1Mose", "1 Mose", "Mose1", "1M", "1 Mose", "Genesis", "1.Buch Mose");
        Add(2,  "2Mose", "2 Mose", "Mose2", "2M", "2.Buch Mose", "Exodus");
        Add(3,  "3Mose", "3 Mose", "Mose3", "3M", "3.Buch Mose", "Leviticus");
        Add(4,  "4Mose", "4 Mose", "Mose4", "4M", "4.Buch Mose", "Numeri");
        Add(5,  "5Mose", "5 Mose", "Mose5", "5M", "5.Buch Mose", "Deuteronomium");
        Add(6,  "Josua", "Jos");
        Add(7,  "Richter", "Ri", "Richterbuch");
        Add(8,  "Rut", "Ruth");
        Add(9,  "1Sam", "1 Samuel", "1.Samuel", "1Samue");
        Add(10, "2Sam", "2 Samuel", "2.Samuel", "2Samue");
        Add(11, "1Kön", "1Koe", "1.Könige", "1Koenige", "1König", "1.König");
        Add(12, "2Kön", "2Koe", "2.Könige", "2Koenige", "2König", "2.König");
        Add(13, "1Chr", "1.Chronik", "1Chronik");
        Add(14, "2Chr", "2.Chronik", "2Chronik");
        Add(15, "Esra", "Esr");
        Add(16, "Nehemia", "Neh", "Nehemias");
        Add(17, "Ester", "Est", "Esther");
        Add(18, "Hiob", "Hi", "Job");
        Add(19, "Psalmen", "Psal", "Psm", "Ps", "Psalm");
        Add(20, "Sprüche", "Sprueche", "Spr", "Sprüche Salomos");
        Add(21, "Prediger", "Pred", "Kohelet");
        Add(22, "Hohelied", "Hld", "Hoheslied", "Lied der Lieder");
        Add(23, "Jesaja", "Jes", "Jesaia");
        Add(24, "Jeremia", "Jer", "Hieremias");
        Add(25, "Klagelieder", "Klgl", "Klage");
        Add(26, "Hesekiel", "Hes", "Hezekiel", "Ezechiel");
        Add(27, "Daniel");
        Add(28, "Hosea", "Hos");
        Add(29, "Joel");
        Add(30, "Amos");
        Add(31, "Obadja", "Obad", "Obadias");
        Add(32, "Jona", "Jonas");
        Add(33, "Micha", "Mich", "Mica");
        Add(34, "Nahum");
        Add(35, "Habakuk", "Hab");
        Add(36, "Zefanja", "Zef", "Zephanja");
        Add(37, "Haggai", "Hag");
        Add(38, "Sacharja", "Sach", "Zacharja", "Zech");
        Add(39, "Maleachi", "Mal");
        Add(40, "Matthäus", "Matthaeus", "Matth", "Mt", "Mat");
        Add(41, "Markus", "Mark", "Mk");
        Add(42, "Lukas", "Luk", "Lk");
        Add(43, "Johannes", "Joh", "Jh");
        Add(44, "Apostelgeschichte", "Apg", "Apostelgesch");
        Add(45, "Römer", "Roemer", "Roem", "Röm", "Röm.");
        Add(46, "1Korinther", "1Kor", "1.Korinther", "1Korin");
        Add(47, "2Korinther", "2Kor", "2.Korinther", "2Korin");
        Add(48, "Galater", "Gal");
        Add(49, "Epheser", "Eph", "Epheserbrief");
        Add(50, "Philipper", "Phil", "Philipperbrief");
        Add(51, "Kolosser", "Kol", "Kolosserbrief");
        Add(52, "1Thessalonicher", "1Thess", "1Thess.", "1Thes");
        Add(53, "2Thessalonicher", "2Thess", "2Thess.", "2Thes");
        Add(54, "1Timotheus", "1Tim", "1.Timotheus", "1Tim.");
        Add(55, "2Timotheus", "2Tim", "2.Timotheus", "2Tim.");
        Add(56, "Titus", "Tit");
        Add(57, "Philemon", "Phlm");
        Add(58, "Hebräer", "Hebraer", "Hebr", "Hebr.");
        Add(59, "Jakobus", "Jak", "Jacobus");
        Add(60, "1Petrus", "1Petr", "1.Petrus", "1Petr.");
        Add(61, "2Petrus", "2Petr", "2.Petrus", "2Petr.");
        Add(62, "1Johannes", "1Joh", "1.Johannes", "1Joh.");
        Add(63, "2Johannes", "2Joh", "2.Johannes", "2Joh.");
        Add(64, "3Johannes", "3Joh", "3.Johannes", "3Joh.");
        Add(65, "Judas", "Jud");
        Add(66, "Offenbarung", "Offb", "Apokalypse", "Apk");
        // French
        Add(1,  "Genèse", "Genese", "Ge", "Ge.");
        Add(2,  "Exode", "Ex", "Exo");
        Add(3,  "Lévitique", "Levitique", "Lev", "Lév");
        Add(4,  "Nombres", "Num", "Nb");
        Add(5,  "Deutéronome", "Deuteronome", "Deut", "Dt");
        Add(6,  "Josué", "Jos");
        Add(7,  "Juges", "Jug", "Jg");
        Add(8,  "Ruth", "Rut", "Rt");
        Add(9,  "1Samuel", "1Sam", "1S", "1 Sa");
        Add(10, "2Samuel", "2Sam", "2S", "2 Sa");
        Add(11, "1Rois", "1Ro", "1 Rois", "1R");
        Add(12, "2Rois", "2Ro", "2 Rois", "2R");
        Add(13, "1Chroniques", "1Ch", "1 Ch");
        Add(14, "2Chroniques", "2Ch", "2 Ch");
        Add(15, "Esdras", "Esd", "Esdr");
        Add(16, "Néhémie", "Nehemie", "Néh", "Neh");
        Add(17, "Esther", "Est", "Esth");
        Add(18, "Job", "Jb");
        Add(19, "Psaumes", "Ps", "Psm");
        Add(20, "Proverbes", "Prov", "Pr");
        Add(21, "Ecclésiaste", "Ecclesiaste", "Eccl", "Ecc");
        Add(22, "Cantique", "Cant", "Ct", "Song");
        Add(23, "Ésaïe", "Esaie", "Ésa", "Esa", "Isaïe", "Is");
        Add(24, "Jérémie", "Jeremie", "Jér", "Jer");
        Add(25, "Lamentations", "Lam", "Lm");
        Add(26, "Ézéchiel", "Ezechiel", "Ézé", "Eze", "Ezech");
        Add(27, "Daniel", "Dan", "Dn");
        Add(28, "Osée", "Osee", "Os");
        Add(29, "Joël", "Joel", "Jl");
        Add(30, "Amos", "Am");
        Add(31, "Abdias", "Abdias", "Abd");
        Add(32, "Jonas", "Jon");
        Add(33, "Michée", "Michee", "Mich", "Mi");
        Add(34, "Nahum", "Na");
        Add(35, "Habacuc", "Habacuc", "Hab", "Hc");
        Add(36, "Sophonie", "Sophonies", "Soph", "So");
        Add(37, "Aggée", "Aggee", "Agg", "Ag");
        Add(38, "Zacharie", "Zacharie", "Zac", "Za");
        Add(39, "Malachie", "Malachie", "Mal", "Ml");
        Add(40, "Matthieu", "Mat", "Mt");
        Add(41, "Marc", "Mar", "Mc");
        Add(42, "Luc", "Lk");
        Add(43, "Jean", "Jea", "Jn");
        Add(44, "Actes", "Act", "Ac");
        Add(45, "Romains", "Rom", "Rm");
        Add(46, "1Corinthiens", "1Cor", "1 Co");
        Add(47, "2Corinthiens", "2Cor", "2 Co");
        Add(48, "Galates", "Gal", "Ga");
        Add(49, "Éphésiens", "Ephesiens", "Éph", "Eph", "Ep");
        Add(50, "Philippiens", "Philippiens", "Phil", "Ph");
        Add(51, "Colossiens", "Col");
        Add(52, "1Thessaloniciens", "1Thess", "1 Th");
        Add(53, "2Thessaloniciens", "2Thess", "2 Th");
        Add(54, "1Timothée", "1Tim", "1 Ti");
        Add(55, "2Timothée", "2Tim", "2 Ti");
        Add(56, "Tite", "Tit", "Tt");
        Add(57, "Philémon", "Philemon", "Phlm", "Phm");
        Add(58, "Hébreux", "Hebreux", "Héb", "Heb");
        Add(59, "Jacques", "Jac", "Jc");
        Add(60, "1Pierre", "1Pierre", "1P", "1 Pi");
        Add(61, "2Pierre", "2Pierre", "2P", "2 Pi");
        Add(62, "1Jean", "1Jean", "1J", "1 Je");
        Add(63, "2Jean", "2Jean", "2J", "2 Je");
        Add(64, "3Jean", "3Jean", "3J", "3 Je");
        Add(65, "Jude", "Jud");
        Add(66, "Apocalypse", "Apoc", "Ap", "Apocalypse de Jean");
        // Spanish
        Add(1,  "Génesis", "Genesis", "Gén", "Gen");
        Add(2,  "Éxodo", "Exodo", "Éx", "Ex");
        Add(3,  "Levítico", "Levitico", "Lev");
        Add(4,  "Números", "Numeros", "Num");
        Add(5,  "Deuteronomio", "Deuteronomio", "Deut");
        Add(6,  "Josué", "Josue", "Jos");
        Add(7,  "Jueces", "Jue", "Jdgs");
        Add(8,  "Rut", "Ruth");
        Add(9,  "1Samuel", "1Sam", "1S");
        Add(10, "2Samuel", "2Sam", "2S");
        Add(11, "1Reyes", "1Re", "1 Reyes", "1R");
        Add(12, "2Reyes", "2Re", "2 Reyes", "2R");
        Add(13, "1Crónicas", "1Cronicas", "1Cr");
        Add(14, "2Crónicas", "2Cronicas", "2Cr");
        Add(15, "Esdras", "Esd");
        Add(16, "Nehemías", "Nehemias", "Neh");
        Add(17, "Ester", "Est");
        Add(18, "Job", "Jb");
        Add(19, "Salmos", "Sal", "Sl", "Salmo");
        Add(20, "Proverbios", "Prov", "Pr");
        Add(21, "Eclesiastés", "Eclesiastes", "Ecl", "Ec");
        Add(22, "Cantares", "Cantares", "Cant", "Ct");
        Add(23, "Isaías", "Isaias", "Is", "Isa");
        Add(24, "Jeremías", "Jeremias", "Jer");
        Add(25, "Lamentaciones", "Lam", "Lm");
        Add(26, "Ezequiel", "Ezequiel", "Eze", "Ezq");
        Add(27, "Daniel", "Dan", "Dn");
        Add(28, "Oseas", "Ose", "Os");
        Add(29, "Joel", "Jl");
        Add(30, "Amós", "Amos", "Am");
        Add(31, "Abdías", "Abdias", "Abd");
        Add(32, "Jonás", "Jonas", "Jon");
        Add(33, "Miqueas", "Miqueas", "Miq", "Mi");
        Add(34, "Nahum", "Na");
        Add(35, "Habacuc", "Habacuc", "Hab");
        Add(36, "Sofonías", "Sofonias", "Sof", "So");
        Add(37, "Hageo", "Hageo", "Hag");
        Add(38, "Zacarías", "Zacarias", "Zac", "Za");
        Add(39, "Malaquías", "Malaquias", "Mal", "Ml");
        Add(40, "Mateo", "Mat", "Mt");
        Add(41, "Marcos", "Mar", "Mc");
        Add(42, "Lucas", "Lucas", "Luc", "Lc");
        Add(43, "Juan", "Jua", "Jn");
        Add(44, "Hechos", "Hch", "Hech", "Act");
        Add(45, "Romanos", "Rom", "Rm");
        Add(46, "1Corintios", "1Cor", "1 Co");
        Add(47, "2Corintios", "2Cor", "2 Co");
        Add(48, "Gálatas", "Galatas", "Gal", "Ga");
        Add(49, "Efesios", "Efesios", "Efe", "Eph");
        Add(50, "Filipenses", "Filipenses", "Fil", "Flp");
        Add(51, "Colosenses", "Colosenses", "Col");
        Add(52, "1Tesalonicenses", "1Tesa", "1Tes", "1 Tes");
        Add(53, "2Tesalonicenses", "2Tesa", "2Tes", "2 Tes");
        Add(54, "1Timoteo", "1Tim", "1 Ti");
        Add(55, "2Timoteo", "2Tim", "2 Ti");
        Add(56, "Tito", "Tito", "Tit");
        Add(57, "Filemón", "Filemon", "Flm");
        Add(58, "Hebreos", "Hebreos", "Heb", "Hb");
        Add(59, "Santiago", "Santiago", "San", "Stg");
        Add(60, "1Pedro", "1Pedro", "1Pe", "1 Pe");
        Add(61, "2Pedro", "2Pedro", "2Pe", "2 Pe");
        Add(62, "1Juan", "1Juan", "1Jn", "1 Jn");
        Add(63, "2Juan", "2Juan", "2Jn", "2 Jn");
        Add(64, "3Juan", "3Juan", "3Jn", "3 Jn");
        Add(65, "Judas", "Jud");
        Add(66, "Apocalipsis", "Apocalipsis", "Apoc", "Ap");
        // Italian
        Add(1,  "Genesi", "Ge", "Gen");
        Add(2,  "Esodo", "Es", "Esodo");
        Add(3,  "Levitico", "Lev");
        Add(4,  "Numeri", "Num", "Nm");
        Add(5,  "Deuteronomio", "Deuteronomio", "Dt");
        Add(6,  "Giosuè", "Giosue", "Gio", "Gs");
        Add(7,  "Giudici", "Giud", "Gdc");
        Add(8,  "Rut", "Rt");
        Add(9,  "1Samuele", "1Sam", "1S");
        Add(10, "2Samuele", "2Sam", "2S");
        Add(11, "1Re", "1Re", "1 Re");
        Add(12, "2Re", "2Re", "2 Re");
        Add(13, "1Cronache", "1Cron", "1Cr");
        Add(14, "2Cronache", "2Cron", "2Cr");
        Add(15, "Esdra", "Esd");
        Add(16, "Neemia", "Neemia", "Ne");
        Add(17, "Ester", "Est");
        Add(18, "Giobbe", "Giobbe", "Gb");
        Add(19, "Salmi", "Sal", "Sl", "Sl.");
        Add(20, "Proverbi", "Prov", "Prv");
        Add(21, "Ecclesiaste", "Ecclesiaste", "Ecc", "Qo");
        Add(22, "Cantico", "Cant", "Ct");
        Add(23, "Isaia", "Isa", "Is");
        Add(24, "Geremia", "Ger", "Jr");
        Add(25, "Lamentazioni", "Lam", "Lm");
        Add(26, "Ezechiele", "Ezechiele", "Eze", "Ez");
        Add(27, "Daniele", "Dan", "Dn");
        Add(28, "Osea", "Ose", "Os");
        Add(29, "Gioele", "Gioel", "Gl");
        Add(30, "Amos", "Am");
        Add(31, "Abdia", "Abdia", "Abd");
        Add(32, "Giona", "Giona", "Gion", "Jon");
        Add(33, "Michea", "Mica", "Mi");
        Add(34, "Naum", "Na");
        Add(35, "Abacuc", "Abacuc", "Abc", "Hab");
        Add(36, "Sofonia", "Sofonia", "Sof", "So");
        Add(37, "Aggeo", "Aggeo", "Ag", "Ag.");
        Add(38, "Zaccaria", "Zaccaria", "Zac", "Za");
        Add(39, "Malachia", "Malachia", "Mal", "Ml");
        Add(40, "Matteo", "Matteo", "Mat", "Mt");
        Add(41, "Marco", "Marco", "Mar", "Mc");
        Add(42, "Luca", "Luca", "Luca", "Lc");
        Add(43, "Giovanni", "Giovanni", "Gio", "Gv", "Jn");
        Add(44, "Atti", "Atti", "At", "At.");
        Add(45, "Romani", "Rom", "Rm");
        Add(46, "1Corinzi", "1Cor", "1 Co");
        Add(47, "2Corinzi", "2Cor", "2 Co");
        Add(48, "Galati", "Gal", "Ga");
        Add(49, "Efesini", "Efesini", "Efe", "Ef");
        Add(50, "Filippesi", "Filippesi", "Fil", "Fl");
        Add(51, "Colossesi", "Colossesi", "Col");
        Add(52, "1Tessalonicesi", "1Tess", "1Tes", "1 Ts");
        Add(53, "2Tessalonicesi", "2Tess", "2Tes", "2 Ts");
        Add(54, "1Timoteo", "1Tim", "1 Tm");
        Add(55, "2Timoteo", "2Tim", "2 Tm");
        Add(56, "Tito", "Tito", "Tit");
        Add(57, "Filemone", "Filemone", "Filem", "Flm");
        Add(58, "Ebrei", "Ebrei", "Ebr", "Eb");
        Add(59, "Giacomo", "Giacomo", "Giac", "Gc");
        Add(60, "1Pietro", "1Pietro", "1Pt", "1 Pt");
        Add(61, "2Pietro", "2Pietro", "2Pt", "2 Pt");
        Add(62, "1Giovanni", "1Giovanni", "1Gv", "1 Gv");
        Add(63, "2Giovanni", "2Giovanni", "2Gv", "2 Gv");
        Add(64, "3Giovanni", "3Giovanni", "3Gv", "3 Gv");
        Add(65, "Giuda", "Giuda", "Gd");
        Add(66, "Apocalisse", "Apocalisse", "Apoc", "Ap");
        // Portuguese
        Add(1,  "Gênesis", "Genesis", "Gên", "Gen");
        Add(2,  "Êxodo", "Exodo", "Êx", "Ex");
        Add(3,  "Levítico", "Levitico", "Lev");
        Add(4,  "Números", "Numeros", "Num");
        Add(5,  "Deuteronômio", "Deuteronomio", "Deut");
        Add(6,  "Josué", "Josue", "Jos");
        Add(7,  "Juízes", "Juizes", "Jui", "Jz");
        Add(8,  "Rute", "Rute", "Rt");
        Add(9,  "1Samuel", "1Sam", "1Sm");
        Add(10, "2Samuel", "2Sam", "2Sm");
        Add(11, "1Reis", "1 Reis", "1Rs");
        Add(12, "2Reis", "2 Reis", "2Rs");
        Add(13, "1Crônicas", "1Cronicas", "1Cr");
        Add(14, "2Crônicas", "2Cronicas", "2Cr");
        Add(15, "Esdras", "Esd");
        Add(16, "Neemias", "Ne", "Ne.");
        Add(17, "Ester", "Et", "Est");
        Add(18, "Jó", "Jo", "Jó", "Job");
        Add(19, "Salmos", "Salmos", "Sl", "Sl.");
        Add(20, "Provérbios", "Proverbios", "Pv", "Pr");
        Add(21, "Eclesiastes", "Eclesiastes", "Ec", "Ec.");
        Add(22, "Cânticos", "Canticos", "Ct", "Cn");
        Add(23, "Isaías", "Isaias", "Is", "Is.");
        Add(24, "Jeremias", "Jeremias", "Jr");
        Add(25, "Lamentações", "Lamentacoes", "Lm", "Lm.");
        Add(26, "Ezequiel", "Ezequiel", "Ez");
        Add(27, "Daniel", "Dn", "Dn.");
        Add(28, "Oseias", "Oseias", "Os", "Os.");
        Add(29, "Joel", "Jl", "Jl.");
        Add(30, "Amós", "Amos", "Am", "Am.");
        Add(31, "Obadias", "Obadias", "Ob", "Ob.");
        Add(32, "Jonas", "Jonas", "Jn", "Jn.");
        Add(33, "Miqueias", "Miqueias", "Mq", "Mq.");
        Add(34, "Naum", "Na", "Na.");
        Add(35, "Habacuque", "Habacuque", "Hc", "Hc.");
        Add(36, "Sofonias", "Sofonias", "Sf", "Sf.");
        Add(37, "Ageu", "Ageu", "Ag", "Ag.");
        Add(38, "Zacarias", "Zacarias", "Zc", "Zc.");
        Add(39, "Malaquias", "Malaquias", "Ml", "Ml.");
        Add(40, "Mateus", "Mateus", "Mt", "Mt.");
        Add(41, "Marcos", "Marcos", "Mc", "Mc.");
        Add(42, "Lucas", "Lucas", "Lc", "Lc.");
        Add(43, "João", "Joao", "João", "Jo", "Jo.");
        Add(44, "Atos", "Atos", "At", "At.");
        Add(45, "Romanos", "Romanos", "Rm", "Rm.");
        Add(46, "1Coríntios", "1Corintios", "1Co", "1 Co");
        Add(47, "2Coríntios", "2Corintios", "2Co", "2 Co");
        Add(48, "Gálatas", "Galatas", "Gl", "Gl.");
        Add(49, "Efésios", "Efesios", "Ef", "Ef.");
        Add(50, "Filipenses", "Filipenses", "Fp", "Fp.");
        Add(51, "Colossenses", "Colossenses", "Cl", "Cl.");
        Add(52, "1Tessalonicenses", "1Tessalonicenses", "1Ts", "1 Ts");
        Add(53, "2Tessalonicenses", "2Tessalonicenses", "2Ts", "2 Ts");
        Add(54, "1Timóteo", "1Timoteo", "1Tm", "1 Tm");
        Add(55, "2Timóteo", "2Timoteo", "2Tm", "2 Tm");
        Add(56, "Tito", "Tito", "Tt", "Tt.");
        Add(57, "Filemom", "Filemom", "Fm", "Fm.");
        Add(58, "Hebreus", "Hebreus", "Hb", "Hb.");
        Add(59, "Tiago", "Tiago", "Tg", "Tg.");
        Add(60, "1Pedro", "1Pedro", "1Pe", "1 Pe");
        Add(61, "2Pedro", "2Pedro", "2Pe", "2 Pe");
        Add(62, "1João", "1Joao", "1João", "1Jo", "1 Jo");
        Add(63, "2João", "2Joao", "2João", "2Jo", "2 Jo");
        Add(64, "3João", "3Joao", "3João", "3Jo", "3 Jo");
        Add(65, "Judas", "Jd", "Jd.");
        Add(66, "Apocalipse", "Apocalipse", "Ap", "Ap.");
        // Dutch
        Add(1,  "Genesis", "Gen", "Ge");
        Add(2,  "Exodus", "Ex", "Exod");
        Add(3,  "Leviticus", "Lev");
        Add(4,  "Numeri", "Num", "Nm");
        Add(5,  "Deuteronomium", "Deuteronomium", "Deut", "Dt");
        Add(6,  "Jozua", "Jos", "Joz");
        Add(7,  "Rechters", "Recht", "Ri", "Richt");
        Add(8,  "Rut", "Rt");
        Add(9,  "1Samuël", "1Samuel", "1Sam", "1Sm");
        Add(10, "2Samuël", "2Samuel", "2Sam", "2Sm");
        Add(11, "1Koningen", "1Kon", "1Koning");
        Add(12, "2Koningen", "2Kon", "2Koning");
        Add(13, "1Kronieken", "1Kron", "1Kr");
        Add(14, "2Kronieken", "2Kron", "2Kr");
        Add(15, "Ezra", "Esr");
        Add(16, "Nehemia", "Nehemia", "Ne");
        Add(17, "Ester", "Est");
        Add(18, "Job", "Jb");
        Add(19, "Psalmen", "Psalmen", "Ps", "Sl");
        Add(20, "Spreuken", "Spreuken", "Spr", "Pv");
        Add(21, "Prediker", "Prediker", "Pred", "Ec");
        Add(22, "Hooglied", "Hooglied", "Hgl", "Hl");
        Add(23, "Jesaja", "Jesaja", "Jes", "Js");
        Add(24, "Jeremia", "Jeremia", "Jer", "Jr");
        Add(25, "Klaagliederen", "Klaagliederen", "Klgl", "Kl");
        Add(26, "Ezechiël", "Ezechiel", "Ezech", "Ez");
        Add(27, "Daniël", "Daniel", "Dan", "Dn");
        Add(28, "Hosea", "Hosea", "Hos");
        Add(29, "Joel", "Joel", "Jl");
        Add(30, "Amos", "Amos", "Am");
        Add(31, "Obadja", "Obadja", "Ob", "Obd");
        Add(32, "Jona", "Jona", "Jon");
        Add(33, "Micha", "Micha", "Mich", "Mi");
        Add(34, "Nahum", "Nahum", "Na");
        Add(35, "Habakuk", "Habakuk", "Hab");
        Add(36, "Sefanja", "Sefanja", "Sef", "Zp");
        Add(37, "Haggaï", "Haggai", "Hag");
        Add(38, "Zacharia", "Zacharia", "Zach", "Za");
        Add(39, "Maleachi", "Maleachi", "Mal");
        Add(40, "Matteüs", "Matteus", "Mat", "Mt");
        Add(41, "Markus", "Markus", "Mark", "Mk");
        Add(42, "Lukas", "Lukas", "Luk", "Lk");
        Add(43, "Johannes", "Johannes", "Joh", "Jh");
        Add(44, "Handelingen", "Handelingen", "Hand", "Hd");
        Add(45, "Romeinen", "Romeinen", "Rom", "Rm");
        Add(46, "1Korintiërs", "1Kor", "1 Kor");
        Add(47, "2Korintiërs", "2Kor", "2 Kor");
        Add(48, "Galaten", "Galaten", "Gal", "Gl");
        Add(49, "Efeziërs", "Efeziers", "Efe", "Ef");
        Add(50, "Filippenzen", "Filippenzen", "Fil", "Fp");
        Add(51, "Kolosssen", "Kolossenzen", "Kol", "Kl");
        Add(52, "1Tessalonicenzen", "1Thess", "1 Tes");
        Add(53, "2Tessalonicenzen", "2Thess", "2 Tes");
        Add(54, "1Timoteüs", "1Tim", "1 Tim");
        Add(55, "2Timoteüs", "2Tim", "2 Tim");
        Add(56, "Titus", "Titus", "Tit");
        Add(57, "Filemon", "Filemon", "Filem", "Fm");
        Add(58, "Hebreeën", "Hebreeen", "Hebr", "Hb");
        Add(59, "Jakobus", "Jakobus", "Jak", "Jk");
        Add(60, "1Petrus", "1Petrus", "1Petr", "1 Pt");
        Add(61, "2Petrus", "2Petrus", "2Petr", "2 Pt");
        Add(62, "1Johannes", "1Johannes", "1Joh", "1 Joh");
        Add(63, "2Johannes", "2Johannes", "2Joh", "2 Joh");
        Add(64, "3Johannes", "3Johannes", "3Joh", "3 Joh");
        Add(65, "Judas", "Judas", "Jud");
        Add(66, "Openbaring", "Openbaring", "Openb", "Ob");
        // Russian (Cyrillic)
        Add(1, "Бытие", "Быт", "Быт.");
        Add(2, "Исход", "Исх", "Исх.");
        Add(3, "Левит", "Левит.", "Лев.");
        Add(4, "Числа", "Числ.", "Чис.");
        Add(5, "Второзаконие", "Второзак.", "Втор.");
        Add(6, "Навин", "Нав.", "Книга Иисуса Навина");
        Add(7, "Судьи", "Суд.", "Книга Судей");
        Add(8, "Руфь", "Руф.");
        Add(9, "1Царств", "1 Цар", "1Цар.", "1 Цар.");
        Add(10, "2Царств", "2 Цар", "2Цар.", "2 Цар.");
        Add(11, "3Царств", "3 Цар", "3Цар.", "3 Цар.");
        Add(12, "4Царств", "4 Цар", "4Цар.", "4 Цар.");
        Add(13, "1Паралипоменон", "1 Пар", "1Пар.", "1 Пар.");
        Add(14, "2Паралипоменон", "2 Пар", "2Пар.", "2 Пар.");
        Add(15, "1Ездра", "Ездра", "Езд.", "1 Ездра");
        Add(16, "Неемия", "Неем.");
        Add(17, "Есфирь", "Есф.", "Есфирь.");
        Add(18, "Иов", "Иов.");
        Add(19, "Псалтирь", "Псал", "Псал.", "Пс.");
        Add(20, "Притчи", "Прит.", "Притч.");
        Add(21, "Екклесиаст", "Еккл.");
        Add(22, "Песнь Песней", "Песнь", "Песн.", "Песнь песней.");
        Add(23, "Исаия", "Иса.", "Ис.");
        Add(24, "Иеремия", "Иер.", "Иерем.");
        Add(25, "Плач", "Плач.");
        Add(26, "Иезекииль", "Иез.", "Иезек.");
        Add(27, "Даниил", "Дан.");
        Add(28, "Осия", "Ос.");
        Add(29, "Иоиль", "Иоил.");
        Add(30, "Амос", "Ам.");
        Add(31, "Авдий", "Авд.");
        Add(32, "Иона", "Ион.");
        Add(33, "Михей", "Мих.");
        Add(34, "Наум", "Наум.");
        Add(35, "Аввакум", "Авв.");
        Add(36, "Софония", "Соф.");
        Add(37, "Аггей", "Агг.");
        Add(38, "Захария", "Зах.");
        Add(39, "Малахия", "Мал.");
        Add(40, "От Матфея", "Мф", "Мф.", "Матфея");
        Add(41, "От Марка", "Мк", "Мк.", "Марка");
        Add(42, "От Луки", "Лк", "Лк.", "Луки");
        Add(43, "От Иоанна", "Ин", "Иоанна", "Иоан.");
        Add(44, "Деяния", "Деян.", "Деян");
        Add(45, "Римлянам", "Рим.", "Рим");
        Add(46, "1Коринфянам", "1 Кор", "1Кор.", "1 Кор.");
        Add(47, "2Коринфянам", "2 Кор", "2Кор.", "2 Кор.");
        Add(48, "Галатам", "Гал.", "Галатам");
        Add(49, "Ефесянам", "Еф.", "Ефесянам");
        Add(50, "Филиппийцам", "Флп", "Флп.");
        Add(51, "Колоссянам", "Кол", "Кол.");
        Add(52, "1Фессалоникийцам", "1 Фес", "1Фес.", "1 Фес.");
        Add(53, "2Фессалоникийцам", "2 Фес", "2Фес.", "2 Фес.");
        Add(54, "1Тимофею", "1 Тим", "1Тим.", "1 Тим.");
        Add(55, "2Тимофею", "2 Тим", "2Тим.", "2 Тим.");
        Add(56, "Титу", "Тит", "Тит.");
        Add(57, "Филимону", "Флм", "Флм.");
        Add(58, "Евреям", "Евр.", "Евреям");
        Add(59, "Иакова", "Иак", "Иак.", "Иакова");
        Add(60, "1Петра", "1 Пет", "1Пет.", "1 Пет.");
        Add(61, "2Петра", "2 Пет", "2Пет.", "2 Пет.");
        Add(62, "1Иоанна", "1 Ин", "1Ин.", "1 Ин.");
        Add(63, "2Иоанна", "2 Ин", "2Ин.", "2 Ин.");
        Add(64, "3Иоанна", "3 Ин", "3Ин.", "3 Ин.");
        Add(65, "Иуды", "Иуд", "Иуд.");
        Add(66, "Откровение", "Откр", "Откр.", "Откровение Иоанна");
        return d.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray());
    }

    private static Dictionary<string, int> BuildMap()
    {
        var m = new Dictionary<string, int>();
        foreach (var (b, names) in Aliases())
            foreach (var n in names)
                if (!m.ContainsKey(n)) m[n] = b;
        return m;
    }

    private static string Norm(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            if (ch is ' ' or '_' or '.') continue;
            if (ch >= '０' && ch <= '９') { sb.Append((char)('0' + ch - '０')); continue; }
            sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    public static int BookOf(string token)
    {
        if (string.IsNullOrEmpty(token)) return 0;
        return AliasMap.TryGetValue(Norm(token), out var b) ? b : 0;
    }

    public sealed class Ref
    {
        public int Book, Chapter, FromVerse, ToChapter, ToVerse;
        public bool HasEnd;      // explicit range end
        public int Book2;        // second book token (0 = same as Book)
    }

    // Book token: optional numeric prefix ("1Sam", "1 "), then letters —
    // \p{L} covers Latin (incl. accents), Cyrillic, kana, kanji and hangul.
    private const string BookTok = @"(?:[0-9]{1,2}\s*)?[\p{L}][\p{L}0-9]{0,11}";
    private const string Sep = @"[:：.．,，]";
    private const string Dash = @"[-–—~〜～至]";

    // BOOK CH:V  [-|to|至]  [BOOK2] [CH2:]V2
    private static readonly Regex RefRe = new(
        $@"(?<b1>{BookTok})\s*[._]?\s*(?<c1>\d{{1,3}})\s*{Sep}\s*(?<v1>\d{{1,3}})" +
        $@"(?:\s*(?:{Dash}|\bto\b|から)\s*(?:(?<b2>{BookTok})\s*[._]?\s*)?" +
        $@"(?:(?<c2>\d{{1,3}})\s*{Sep}\s*)?(?<v2>\d{{1,3}}))?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // bare "CH:V" or "CH:V-V" without a book name
    private static readonly Regex BareRe = new(
        @"(?<![\d:])(?<c1>\d{1,3})\s*[:：.．,，]\s*(?<v1>\d{1,3})(?:\s*(?:[-–—~〜～至]|\bto\b)\s*(?:(?<c2>\d{1,3})\s*[:：.．,，]\s*)?(?<v2>\d{1,3}))?(?!\d)",
        RegexOptions.Compiled);

    /// <summary>Normalizes a header line for reference parsing:
    /// full-width digits/colons, CJK 章/節 markers, range dashes.</summary>
    private static string Normalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            if (ch >= '０' && ch <= '９') { sb.Append((char)('0' + ch - '０')); continue; }
            switch (ch)
            {
                case '：': sb.Append(':'); break;
                case '．': case '。': sb.Append('.'); break;
                case '〜': case '～': sb.Append('~'); break;
                case '章': sb.Append(':'); break;
                case '節': case '节': break;          // drop verse marker
                case '第': break;                     // 第1章 -> 1:
                default: sb.Append(ch); break;
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// Finds scripture references within the first <paramref name="maxLines"/>
    /// non-empty lines of an HTML fragment.
    /// <paramref name="fallbackBook"/> is used when a reference carries no book
    /// name (0 = none).
    /// </summary>
    public static List<Ref> FindAllInHeader(string? html, int fallbackBook = 0, int maxLines = 4)
    {
        var result = new List<Ref>();
        if (string.IsNullOrEmpty(html)) return result;
        var text = Regex.Replace(html, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"</(p|div|tr|li|h[1-6])>", "\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<[^>]+>", " ");
        text = System.Net.WebUtility.HtmlDecode(text);

        var lines = text.Split('\n')
            .Select(l => Normalize(l.Trim()))
            .Where(l => l.Length > 0)
            .Take(maxLines)
            .ToList();

        foreach (var line in lines)
        {
            var pos = 0;
            while (pos < line.Length && result.Count < 12)
            {
                var m = RefRe.Match(line, pos);
                if (!m.Success) break;
                var b1 = BookOf(m.Groups["b1"].Value);
                if (b1 == 0) { pos = m.Index + 1; continue; }
                var r = new Ref
                {
                    Book = b1,
                    Chapter = int.Parse(m.Groups["c1"].Value),
                    FromVerse = int.Parse(m.Groups["v1"].Value),
                };
                if (m.Groups["v2"].Success)
                {
                    r.HasEnd = true;
                    var b2s = m.Groups["b2"].Value;
                    r.Book2 = b2s.Length > 0 ? BookOf(b2s) : 0;
                    if (r.Book2 == 0) r.Book2 = b1;
                    r.ToChapter = m.Groups["c2"].Success
                        ? int.Parse(m.Groups["c2"].Value)
                        : r.Chapter;
                    r.ToVerse = int.Parse(m.Groups["v2"].Value);
                }
                result.Add(r);
                pos = m.Index + m.Length;
            }
            // bare CH:V reference — inherit the row's book
            if (fallbackBook > 0 && result.Count == 0)
            {
                var bm = BareRe.Match(line);
                if (bm.Success)
                {
                    result.Add(new Ref
                    {
                        Book = fallbackBook,
                        Chapter = int.Parse(bm.Groups["c1"].Value),
                        FromVerse = int.Parse(bm.Groups["v1"].Value),
                        ToChapter = bm.Groups["c2"].Success
                            ? int.Parse(bm.Groups["c2"].Value) : int.Parse(bm.Groups["c1"].Value),
                        ToVerse = bm.Groups["v2"].Success
                            ? int.Parse(bm.Groups["v2"].Value) : int.Parse(bm.Groups["v1"].Value),
                        HasEnd = bm.Groups["v2"].Success,
                    });
                }
            }
        }
        return result;
    }

    /// <summary>First reference found, or null.</summary>
    public static Ref? FindInHeader(string? html, int fallbackBook = 0, int maxLines = 4)
    {
        var l = FindAllInHeader(html, fallbackBook, maxLines);
        return l.Count > 0 ? l[0] : null;
    }
}
