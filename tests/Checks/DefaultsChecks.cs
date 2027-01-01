using System.Text.Json;
using WhisperWindows;

// What a new installation starts with, and what an update must leave alone.
internal static class DefaultsChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var fresh=new MainWindow.UserSettings();
        check(fresh is {OverlayPosition:"BottomCenter",IndicatorTheme:"Match",ProcessingTheme:"Match",OverlayStyle:"Studio",
            Animation:"Default",Appearance:"System",SmartFormat:true,SmartEdit:true,DirectType:true,SpokenLists:false,Persist:false,
            CleanupLevel:1,AutoCutoffMinutes:90,Excerpts:true,DetectSpeakers:true,VoiceMode:0},"new installations use the chosen defaults");
        var old=JsonSerializer.Deserialize<MainWindow.UserSettings>("{\"TourSeen\":true}")!;
        check(old is {OverlayPosition:"Caret",IndicatorTheme:"Default",ProcessingTheme:"TheOG",SmartFormat:false,SmartEdit:false,
            DirectType:false,CleanupLevel:0,AutoCutoffMinutes:0,Excerpts:false,IdleMinutes:0},"an older settings file keeps the earlier behavior");
        var chosen=JsonSerializer.Deserialize<MainWindow.UserSettings>(JsonSerializer.Serialize(new MainWindow.UserSettings
            {OverlayPosition="Cursor",IndicatorTheme="Aurora",ProcessingTheme="TheOG",SmartFormat=false,CleanupLevel=3,AutoCutoffMinutes=0,Excerpts=false}))!;
        check(chosen is {OverlayPosition:"Cursor",IndicatorTheme:"Aurora",ProcessingTheme:"TheOG",SmartFormat:false,SmartEdit:true,
            CleanupLevel:3,AutoCutoffMinutes:0,Excerpts:false},"saved choices win over both sets of defaults");

        check(MainWindow.TourLanguageFor("en")=="en" && MainWindow.TourLanguageFor(" FR ")=="fr" && MainWindow.TourLanguageFor("ja")=="ja" &&
            MainWindow.TourLanguageFor("sv")=="european" && MainWindow.TourLanguageFor("hi")=="auto" && MainWindow.TourLanguageFor("eu")=="auto" &&
            MainWindow.TourLanguageFor(null)=="auto","the tour starts from the Windows language");

        // Light cleanup is on by default, so it must not delete real words.
        string Light(string text,string? language=null,int lean=0)=>TextRules.Cleanup(text,1,language,lean);
        check(Light("Wir treffen uns um 5 Uhr.","de")=="Wir treffen uns um 5 Uhr." && Light("Wir treffen uns um zehn.")=="Wir treffen uns um zehn." &&
            Light("Eu quero comprar um carro.","pt")=="Eu quero comprar um carro." && Light("Eu quero comprar um carro.")=="Eu quero comprar um carro." &&
            Light("Um momento.","pt")=="Um momento." && Light("Um momento.")=="Um momento." && Light("Uhm, um momento.","pt")=="um momento.",
            "“um” stays in German and Portuguese");
        check(Light("Um, yes.")=="yes." && Light("So um I think we can go.")=="So I think we can go." && Light("Um hello","en")=="hello" &&
            !TranscriptClipboard.HasWords(Light("Um.")) && Light("Umm, uh, ok")=="ok" && Light("Um maybe",null,12)=="maybe" && Light("Um Himmels willen",null,-12)=="Um Himmels willen",
            "fillers still leave English speech");
        string Format(string text,string? language=null)=>SpokenText.Apply(text,false,true,false,language);
        check(Format("kawa i herbata","pl")=="Kawa i herbata" && Format("kawa i herbata")=="Kawa i herbata" &&
            Format("il comma 2 della legge","it")=="Il comma 2 della legge" && Format("il comma 2 della legge")=="Il comma 2 della legge" &&
            Format("um 5 am Montag","de")=="Um 5 am Montag","English punctuation rules leave other languages alone");
        check(Format("yes i think so comma at 5 pm")=="Yes I think so, at 5 PM" && Format("hello comma friend","en")=="Hello, friend",
            "English punctuation rules still apply to English");
    }
}
