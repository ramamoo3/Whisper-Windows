using System.Text.RegularExpressions;

namespace WhisperWindows;

// Some cleanup rules only suit English. "Um" means "at" in German and "a" in
// Portuguese, "i" means "and" in Polish, and an Italian "comma" is a clause.
internal static class EnglishText
{
    private static HashSet<string> Words(string list)=>new(list.Split(' '),StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Common=Words(
        "the and is are was were you we they he she it have has had that this these those with of to my me your our his her " +
        "what when where why how who for not be been will would can could should but if about from at just okay ok yes " +
        "i'm i'll i've it's that's don't let's let please there here on or as do did does think know like get go going " +
        "hello hi thanks thank today tomorrow yesterday meeting meet because then than some any all one two three new make want need");
    // Words that are not also common in English.
    private static readonly HashSet<string> Foreign=Words(
        "der das und ist nicht ich ein eine einen einem zu mit auf für von wir sie aber auch uhr wenn kann haben bei nach noch dem den des es zehn elf " +
        "que não uma para com você ele ela isso foi está são muito tem por seu sua minha meu mais já só quero preciso em da na " +
        "il gli che non di della del dei per con sono è questo questa anche della nel alla " +
        "nie jest się że oraz jak tak czy na ale od dla kawa " +
        "och og att det är jag jeg på som har för til till ikke inte med vi av af " +
        "el los las una pero muy y se le les est pas je vous nous et dans pour sur au " +
        "het een niet ik van voor dat maar ook zijn wij naar om");
    private static readonly HashSet<string> UmIsAWord=["de","pt","lb","is","fo","cs","sl","hr","bs","sr"];
    private static readonly Regex Word=new(@"[\p{L}\p{M}]+(?:['’][\p{L}]+)*");

    // Above zero for English, below zero for another language, zero when the
    // words don't tell. A chosen language always wins over a guess.
    internal static int Score(string text,string? language=null)
    {
        language=language?.Trim().ToLowerInvariant();
        if(language is {Length:>0} and not "auto") return language=="en" ? 1000 : -1000;
        int score=0;
        foreach(Match match in Word.Matches(text))
        {
            var word=match.Value.Replace('’','\'');
            if(Common.Contains(word)) score++;
            else if(Foreign.Contains(word) || word.Any(c=>c>127)) score--;
        }
        return score;
    }

    // "lean" is the score of the conversation so far. It settles short turns.
    internal static bool UmIsFiller(string text,string? language,int lean)
    {
        language=language?.Trim().ToLowerInvariant();
        if(language is {Length:>0} and not "auto") return !UmIsAWord.Contains(language);
        int score=Score(text);
        return (score!=0 ? score : lean)>0;
    }
}
