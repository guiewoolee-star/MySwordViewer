namespace MySwordViewer;

/// <summary>
/// Standard Protestant Bible book order used by MySword's numeric Book column
/// (1 = Genesis ... 39 = Malachi, 40 = Matthew ... 66 = Revelation).
/// </summary>
public static class BookNames
{
    public static readonly string[] OldTestament =
    {
        "Genesis", "Exodus", "Leviticus", "Numbers", "Deuteronomy", "Joshua", "Judges", "Ruth",
        "1 Samuel", "2 Samuel", "1 Kings", "2 Kings", "1 Chronicles", "2 Chronicles",
        "Ezra", "Nehemiah", "Esther", "Job", "Psalms", "Proverbs", "Ecclesiastes", "Song of Solomon",
        "Isaiah", "Jeremiah", "Lamentations", "Ezekiel", "Daniel", "Hosea", "Joel", "Amos",
        "Obadiah", "Jonah", "Micah", "Nahum", "Habakkuk", "Zephaniah", "Haggai", "Zechariah", "Malachi"
    };

    public static readonly string[] NewTestament =
    {
        "Matthew", "Mark", "Luke", "John", "Acts", "Romans", "1 Corinthians", "2 Corinthians",
        "Galatians", "Ephesians", "Philippians", "Colossians", "1 Thessalonians", "2 Thessalonians",
        "1 Timothy", "2 Timothy", "Titus", "Philemon", "Hebrews", "James", "1 Peter", "2 Peter",
        "1 John", "2 John", "3 John", "Jude", "Revelation"
    };

    public static string NameOf(int book)
    {
        if (book >= 1 && book <= OldTestament.Length) return OldTestament[book - 1];
        if (book >= 40 && book <= 66) return NewTestament[book - 40];
        return $"Book {book}";
    }
}
