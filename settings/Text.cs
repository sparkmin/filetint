using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FileTintSettings {

// Screen text, from strings\<language>.json (the words of File Explorer's menu and the installer too) inside the app. The
// language is the one picked with the globe button beside the list's title (HKEY_CURRENT_USER\Software\FileTint
// SettingsLanguage), or with none picked Windows' display language when there is text for it, else English. A text a
// language lacks is said in English. A Windows in Traditional Chinese gets English: zh.json is in Simplified.
internal static class T {
    // the languages there is text for, in the order the globe button's menu lists them: English, Korean and Japanese, then
    // any other by its code
    static readonly string[] First={"en","ko","ja"};
    public static readonly string[] Languages=typeof(T).Assembly.GetManifestResourceNames()
        .Where(n=>n.StartsWith("FileTintSettings.Strings.") && n.EndsWith(".json")).Select(n=>n["FileTintSettings.Strings.".Length..^".json".Length])
        .OrderBy(c=>Array.IndexOf(First,c) is int i && i>=0?i:First.Length).ThenBy(c=>c,StringComparer.Ordinal).ToArray();
    // Windows' display language (as there is text for it), the one picked ("" for none, or for one there is no text for),
    // and the one shown
    public static readonly string Windows=WindowsLanguage();
    public static readonly string Picked=SavedLanguage(),Language=Picked.Length>0?Picked:Windows;
    public static readonly bool Ko=Language=="ko";
    static string WindowsLanguage(){
        for(var c=CultureInfo.CurrentUICulture;c.Name.Length>0;c=c.Parent)if(c.Name=="zh-Hant")return "en";
        string code=CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return Languages.Contains(code)?code:"en";
    }
    static string SavedLanguage(){
        using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\FileTint")){
            string code=key?.GetValue("SettingsLanguage") as string;
            return Languages.Contains(code)?code:"";
        }
    }
    static readonly Dictionary<string,string> English=Load("en"),Words=Language=="en"?English:Load(Language);
    static Dictionary<string,string> Load(string language){
        var words=new Dictionary<string,string>();
        using(var stream=typeof(T).Assembly.GetManifestResourceStream("FileTintSettings.Strings."+language+".json"))
        using(var json=JsonDocument.Parse(stream))
            foreach(var p in json.RootElement.EnumerateObject())words[p.Name]=p.Value.GetString();
        return words;
    }
    // a language's name in itself, for the globe button's menu
    public static string NameOf(string language){return Load(language)["LanguageName"];}
    // the text for key; with values, each {name} in it replaced by its value; with a number, its ".one" form when the
    // number is 1 and the language has one ("1 rule"), or English's when the language lacks the text; an array's items
    // are kept with | between them
    static string S(string key){return Words.TryGetValue(key,out var text) || English.TryGetValue(key,out text)?text:key;}
    static string F(string key,params (string Name,object Value)[] values){
        return Regex.Replace(S(key),@"\{(\w+)\}",m=>{foreach(var v in values)if(v.Name==m.Groups[1].Value)return Convert.ToString(v.Value,CultureInfo.CurrentCulture);return m.Value;});
    }
    static string P(string key,int n,params (string Name,object Value)[] values){
        return F(n==1 && (Words.ContainsKey(key+".one") || !Words.ContainsKey(key) && English.ContainsKey(key+".one"))?key+".one":key,values);
    }
    static string[] A(string key){return S(key).Split('|');}
    // a width laid out for the words of Korean, English (and any other language), and Japanese
    public static double Fit(double ko,double en,double ja){return Ko?ko:Language=="ja"?ja:en;}
    // the windows' fonts when the language needs its own (Japanese: Japanese forms of the kanji, not Malgun Gothic's; null:
    // the theme's); the Explorer previews' font; and the language the menus and tool tips, which do not take a window's
    // font, are told the text is in (Japanese: ja-JP, for the same forms there; null: none)
    public static readonly string Font=S("Font") is {Length:>0} f?f:null,
        PreviewFont=S("PreviewFont"),
        XmlLanguage=S("XmlLanguage") is {Length:>0} x?x:null;

    public static readonly string Title=S("Title");
    public static readonly string Rules=S("Rules");
    public static readonly string Add=S("Add");
    public static readonly string ListWidth=S("ListWidth"); // the edge between the list and the editor, for screen readers
    // the view choice beside the list's title: the list and the editor side by side, or one at a time
    public static readonly string TwoColumns=S("TwoColumns"), OneColumn=S("OneColumn"),
        WidenForTwo=S("WidenForTwo");
    // the globe button beside the list's title, and its menu's first line: Windows' language, named in itself
    public static readonly string LanguageButton=S("LanguageButton");
    public static string FollowWindows(){return F("FollowWindows",("name",NameOf(Windows)));}
    // the info button beside the globe, the link under the version it shows, and what is said, over the address, when no browser opens
    public static readonly string AboutFileTint=S("AboutFileTint"), NewVersions=S("NewVersions"), NoBrowser=S("NoBrowser");
    public static readonly string Scope=S("Scope");
    // the caption while no rule has a folder: the list has no folder lines then
    public static readonly string Order=S("Order");
    public static string Count(int on,int all){return F("Count",("on",on),("all",all));}
    // a folded folder line: how many rules it hides
    public static string RuleCount(int n){return P("RuleCount",n,("n",n));}
    public static readonly string Folded=S("Folded");
    public static readonly string NewRule=S("NewRule");
    public static readonly string Untitled=S("Untitled");
    public static string CopyName(string name){return F("CopyName",("name",name));}
    public static readonly string Chip=S("Chip");
    public static readonly string SwitchName=S("SwitchName");
    public static readonly string Fix=S("Fix"),FixColor=S("FixColor");
    // a rule that never had valid conditions and has nothing wrong typed: in the list, and beside its name
    public static readonly string Waiting=S("Waiting"),NotYet=S("NotYet");
    public static readonly string RuleName=S("RuleName");
    public static readonly string Applied=S("Applied");
    public static readonly string NotApplied=S("NotApplied");
    public static readonly string NotSaved=S("NotSaved");
    public static readonly string More=S("More");
    public static readonly string Duplicate=S("Duplicate"), MoveUp=S("MoveUp"), MoveDown=S("MoveDown"), Delete=S("Delete");
    public static string Deleted(string name){return F("Deleted",("name",name));}
    public static readonly string Undo=S("Undo"), Close=S("Close");
    public static readonly string FirstTitle=S("FirstTitle");
    public static readonly string FirstBody=S("FirstBody");
    public static readonly string SaveFailed=S("SaveFailed");
    // rules.ini that cannot be read when the app opens (the app then does not open), and the lock another writer holds
    public static readonly string ReadFailed=S("ReadFailed");
    public static readonly string ReadFailedBody=S("ReadFailedBody");
    public static readonly string RulesBusy=S("RulesBusy");
    // the list window's save: the change stays and is written later (the new-rule window says RulesBusy)
    public static readonly string RulesBusyKept=S("RulesBusyKept");
    // closing with a change that could not be written, and the question's buttons; the button of a message alone
    public static readonly string CloseUnsaved=S("CloseUnsaved");
    public static readonly string CloseWithoutSaving=S("CloseWithoutSaving"), KeepOpen=S("KeepOpen"), Ok=S("Ok");
    // this window's list and what was added elsewhere meanwhile come to more than the limit (max)
    public static string RulesOver(int max){return F("RulesOver",("max",max.ToString("N0")));}
    public static string ItemsOver(int max){return F("ItemsOver",("max",max.ToString("N0")));}

    // under the list: the counts against their limits ("규칙 3/100 · 항목 12/500"), and the dialog that sets the limits
    public static string LimitsLine(int rules,int maxRules,int items,int maxItems){
        return F("LimitsLine",("rules",rules.ToString("N0")),("maxRules",maxRules.ToString("N0")),("items",items.ToString("N0")),("maxItems",maxItems.ToString("N0")));
    }
    public static readonly string ChangeLimits=S("ChangeLimits"),
        LimitItems=S("LimitItems"), Defaults=S("Defaults"), Save=S("Save"),
        LimitsNote=S("LimitsNote");
    // under a limit's field: how many there are and the most it can be, or why the number typed cannot be one
    public static string LimitNow(int count,int top){return F("LimitNow",("count",count.ToString("N0")),("top",top.ToString("N0")));}
    public static string LimitBelow(int count){return F("LimitBelow",("n",count.ToString("N0")));}
    public static string LimitAbove(int top){return F("LimitAbove",("top",top.ToString("N0")));}
    public static readonly string LimitLeast=S("LimitLeast"), LimitNumber=S("LimitNumber");

    // items painted directly (from the File Explorer menu, or chosen here)
    public static readonly string ItemsCaption=S("ItemsCaption");
    public static string CountWithItems(int on,int all,int items){return P("CountWithItems",items,("on",on),("all",all),("items",items));}
    // a folded folder line: how many rules and items it hides ("규칙 1개, 항목 1개")
    public static string TreeCount(int rules,int items){
        var parts=new List<string>();
        if(rules>0 || items==0)parts.Add(RuleCount(rules));
        if(items>0)parts.Add(P("ItemCount",items,("n",items)));
        return string.Join(S("Comma"),parts);
    }
    public static readonly string AddMore=S("AddMore"),
        PickFile=S("PickFile"), PickItemFolder=S("PickItemFolder");
    public static readonly string PaintedDirectly=S("PaintedDirectly"), NotPainted=S("NotPainted"), Missing=S("Missing");
    // a rule named in a sentence: "‘견적’ 규칙", "이름 없는 규칙"; "the “Quotes” rule", "an untitled rule"
    public static string RuleRef(string name){return name.Trim().Length>0?F("RuleRef",("name",name)):S("RuleRefUntitled");}
    // an item's second line in the list
    public static string LeftOut(string rule){return rule==null?NotPainted:F("LeftOut",("rule",rule.Trim().Length>0?F("LeftOutName",("name",rule)):S("LeftOutUntitled")));}
    public static readonly string ChosenItem=S("ChosenItem"), LastPlace=S("LastPlace"), ShowInExplorer=S("ShowInExplorer");
    public static readonly string MissingText=S("MissingText"),
        MissingNote=S("MissingNote"), RemoveFromList=S("RemoveFromList");
    public static readonly string HowToPaint=S("HowToPaint"), PaintThis=S("PaintThis"), DontPaint=S("DontPaint");
    // under "How to paint": rule is the rule that paints the item otherwise (null: none)
    public static string MethodNote(bool skip,string rule){
        // {rule} as in a sentence, {Rule} as it starts one
        if(skip)return rule==null?S("SkipNoRule"):F("SkipRule",("rule",RuleRef(rule)),("Rule",Cap(RuleRef(rule))));
        return rule==null?S("FirstNoRule"):F("FirstRule",("rule",RuleRef(rule)),("Rule",Cap(RuleRef(rule))));
    }
    static string Cap(string text){return char.ToUpperInvariant(text[0])+text.Substring(1);}
    public static readonly string Follow=S("Follow");
    public static string[] FollowLines(string drive){
        return new[]{F("FollowDrive",("drive",drive)),S("FollowCopies"),S("FollowOtherDrive")};
    }
    // an item that is not followed: on FAT or exFAT (system), a network location (system null), or else ("")
    public static string NoFollow(string drive,string system){
        string tail=S("NoFollowTail");
        if(system==null)return S("NoFollowNetwork")+tail;
        if(system.Length>0)return F("NoFollowDrive",("drive",drive),("system",system))+tail;
        return S("NoFollowItem")+tail;
    }
    public static string ItemDeleted(string name){return F("ItemDeleted",("name",name));}
    public static readonly string FirstMenu=S("FirstMenu");
    // the same when File Explorer's first menu has no 추가 옵션 표시 (Windows Settings: 더 많은 옵션 표시 off)
    public static readonly string FirstMenuShift=S("FirstMenuShift");
    // under the list, while there are rules or items
    public static readonly string MenuHint=S("MenuHint");
    public static readonly string OpenMenuSettings=S("OpenMenuSettings");
    // the Explorer preview for an item: rows above and below it
    public static readonly string[] ItemPreviewNames=A("ItemPreviewNames");

    // the new-rule window (File Explorer menu: New rule from this name)
    public static readonly string NewRuleTitle=S("NewRuleTitle");
    public static string NewRuleIntro(string name){return F("NewRuleIntro",("name",name));}
    // the same from a folder's empty space (File Explorer menu: New rule for this folder)
    public static string NewRuleInIntro(string folder){return F("NewRuleInIntro",("folder",folder));}
    public static readonly string NewRuleHint=S("NewRuleHint"),
        OtherColor=S("OtherColor"), Cancel=S("Cancel");
    public static string RulesFull(int max){return F("RulesFull",("max",max.ToString("N0")));}
    public static readonly string[] ColorNames=A("ColorNames");
    public static readonly string[] Colors={"#FFDB6E","#BFE8C4","#B6EADA","#D3E2FF","#FFD3E6","#E2D6FF"};

    // where a rule applies
    public static readonly string Where=S("Where"), AllFolders=S("AllFolders"), OneFolder=S("OneFolder"),
        Subfolders=S("Subfolders"), FolderSample=S("FolderSample"),
        FolderGone=S("FolderGone");
    // a rule's folders, one line each (the new-rule window has one: OneFolder, Subfolders), and the folders the rules for
    // every folder do not paint in
    public static readonly string TheseFolders=S("TheseFolders"), SubfoldersShort=S("SubfoldersShort"), AddFolder=S("AddFolder"),
        AlreadyListed=S("AlreadyListed"),
        FoldersFull=S("FoldersFull"),
        ExcludedFull=S("ExcludedFull"),
        ExcludeTitle=S("ExcludeTitle"),
        ExcludeNote=S("ExcludeNote"),
        KeepsExcluded=S("KeepsExcluded");
    // the folders one rule does not paint in, under its own folders (the title and the note only while it has some)
    public static readonly string RuleExcludeTitle=S("RuleExcludeTitle"),
        RuleExcludeNote=S("RuleExcludeNote"),
        AddRuleExclude=S("AddRuleExclude"),
        RuleExcludedFull=S("RuleExcludedFull");
    // a rule's tooltip in the list, after its summary: the folders it skips
    public static string WithSkipped(string tip,Site[] skipped){return skipped.Length==0?tip:tip+"\n"+F("Skips",("folders",string.Join(S("Comma"),skipped.Select(s=>s.Folder))));}
    // the [Exclude] lines File Explorer cannot read, under the excluded folders
    public static readonly string OddNote=S("OddNote"),
        RemoveAll=S("RemoveAll");
    public static string OddTitle(int n){return P("OddTitle",n,("n",n));}
    public static string OddValue(string value){return F("OddValue",("value",value));}
    // a folder line's path box, for screen readers: "폴더 2", "제외한 폴더 2", "뺄 폴더 2" (one rule's)
    public static string FolderNumber(bool excluded,int n){return F(excluded?"ExcludedNumber":"FolderNumber",("n",n));}
    public static string SkipNumber(int n){return F("SkipNumber",("n",n));}
    // its line's remove button, for screen readers: "제외한 폴더 2 지우기", "Remove excluded folder 2"; a line File Explorer
    // cannot read goes by its path
    // {line} as it is, {lower} with a small first letter
    public static string RemoveNumbered(string line){return F("RemoveNumbered",("line",line),("lower",char.ToLowerInvariant(line[0])+line.Substring(1)));}
    public static string RemovePath(string path){return F("RemovePath",("path",path));}
    // a text box's clear button, for screen readers, with the box's name: "‘규칙 이름’ 칸 지우기"
    public static readonly string ClearBox=S("ClearBox");
    // the excluded folders' line in the list
    public static string ExcludedCount(int n){return n==0?S("ExcludedNone"):F("ExcludedCount",("n",n));}
    // a rule's other folders, after one of them: "외 2곳", "+2 more"
    public static string MorePlaces(int n){return F("MorePlaces",("n",n));}
    // beside a rule's name in the list, its folders other than the one the line is under (here): that one ("C:\세무에도
    // 적용", in three parts with the folder in the middle, so that only the folder is cut short) or how many ("다른 폴더
    // 2곳에도 적용", in the first part); none: three ""
    public static string[] Also(Rule r,string here){
        var others=new[]{r.Folder}.Concat(r.More.Select(s=>s.Folder)).Where(f=>f.Length>0 && !string.Equals(f,here,StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if(others.Count==0)return new[]{"","",""};
        if(others.Count>1)return new[]{F("AlsoMore",("n",others.Count)),"",""};
        string s=S("AlsoIn");int i=s.IndexOf("{folder}",StringComparison.Ordinal);
        return i<0?new[]{s,"",""}:new[]{s[..i],others[0],s[(i+"{folder}".Length)..]};
    }

    public static readonly string Conditions=S("Conditions");
    public static readonly string ConditionsNote=S("ConditionsNote");
    public static readonly string Kind=S("Kind"), Name=S("Name"), WithExt=S("WithExt"), WithExtNote=S("WithExtNote"), MatchCase=S("MatchCase"), MatchCaseNote=S("MatchCaseNote"), Ext=S("Ext"),
        Date=S("Date"), Size=S("Size");
    // the condition boxes' names for screen readers
    public static readonly string KindBoxName=S("KindBoxName"), MatchBoxName=S("MatchBoxName"), DaysName=S("DaysName"), Days2Name=S("Days2Name"),
        DateModeName=S("DateModeName"), Day1Name=S("Day1Name"), Day2Name=S("Day2Name"), SizeValueName=S("SizeValueName"),
        SizeValue2Name=S("SizeValue2Name"), SizeUnitName=S("SizeUnitName"), SizeModeName=S("SizeModeName");
    public static readonly string[] Kinds=A("Kinds");
    // how a name is compared, said before the names: "이름 [다음으로 시작] [견적_]", "Name [starts with] [quote_]"
    public static readonly string[] Matches=A("Matches");
    public static readonly string NameHint=S("NameHint"),
        ExtHint=S("ExtHint"),
        NamePlaceholder=S("NamePlaceholder"), ExtPlaceholder=S("ExtPlaceholder");
    public static string Remove(string chip){return F("RemoveChip",("chip",chip));}
    public static string DayWord(bool range){return S(range?"DayWordRange":"DayWord");}
    public static readonly string[] DateModes=A("DateModes");
    public static readonly string[] SizeModes=A("SizeModes");
    public static readonly string[] Units={"KB","MB","GB"};
    // the boundaries the explorer helper uses: now minus whole days of 24 hours
    static string Stamp(int daysAgo){
        DateTime t=DateTime.UtcNow.AddDays(-daysAgo).ToLocalTime();
        return Ko?t.ToString("yyyy-MM-dd HH:mm"):t.ToString("yyyy-MM-dd ",CultureInfo.InvariantCulture)+t.ToString("t",CultureInfo.CurrentCulture); // the day as the date boxes take it
    }
    public static string DateHint(int days,bool before){return F(before?"DateBefore":"DateSince",("time",Stamp(days)));}
    public static string DateRange(int newer,int older){return F("DateRange",("from",Stamp(older)),("until",Stamp(newer)));} // the older end first
    // days of the month ("yyyy-MM-dd"), in place of a number of days: the same list, said for days
    public static readonly string ByCount=S("ByCount"), ByDay=S("ByDay"), PickDay=S("PickDay");
    public static readonly string[] DayModes=A("DayModes");
    public static string DayHint(string day,bool until){return F(until?"DayUntil":"DayFrom",("day",day));}
    public static string DayRange(string from,string until){return F("DayRange",("from",from),("until",until));}

    public static readonly string ColorTitle=S("ColorTitle"), ColorSpace=S("ColorSpace"), Background=S("Background"),
        TextColor=S("TextColor"), ThemeText=S("ThemeText"), ThemeTextNote=S("ThemeTextNote"), DarkThemeTextNote=S("DarkThemeTextNote"), Preview=S("Preview"),
        PreviewNote=S("PreviewNote"),
        LightTheme=S("LightTheme"), DarkTheme=S("DarkTheme"), UseDark=S("UseDark"),
        Gradient=S("Gradient"), Horizontal=S("Horizontal"), Vertical=S("Vertical"), StartColor=S("StartColor"), EndColor=S("EndColor");
    // the color code boxes' names for screen readers
    public static readonly string HexName=S("HexName"), TextHexName=S("TextHexName"), EndHexName=S("EndHexName"), DarkHexName=S("DarkHexName"),
        DarkTextHexName=S("DarkTextHexName"), DarkEndHexName=S("DarkEndHexName");
    // the Explorer preview: rows above and below the painted one, the painted one, and the time shown on each
    public static readonly string[] PreviewNames=A("PreviewNames");
    public static readonly string PreviewTime=S("PreviewTime");
    public static readonly string ColumnName=S("ColumnName");
    public static readonly string[] FirstNames=A("FirstNames");
    public static readonly string[] FirstTimes=A("FirstTimes");

    // picker
    public static readonly string PickerName=S("PickerName"), RingName=S("RingName"), SquareName=S("SquareName"), Editing=S("Editing");
    public static string About(bool hct){return S(hct?"AboutHct":"AboutHsv");}
    // the three numbers under the picker
    public static string[] AxisNames(bool hct){return A(hct?"AxisHct":"AxisHsv");}
    public static readonly string OnRing=S("OnRing");
    public static string OnSquare(bool hct){return S(hct?"OnSquareHct":"OnSquareHsv");}
    public static string Now(bool hct,double h,double a,double b){return F(hct?"NowHct":"NowHsv",("h",h.ToString("0")),("a",a.ToString("0")),("b",b.ToString("0")));}

    // input errors, and what File Explorer keeps meanwhile
    public static readonly string BadColor=S("BadColor"),
        BadText=S("BadText"),
        BadEnd=S("BadEnd"),
        BadDarkEnd=S("BadDarkEnd"),
        BadDarkColor=S("BadDarkColor"),
        BadDarkText=S("BadDarkText"),
        BadFolder=S("BadFolder"),
        NoCondition=S("NoCondition"),
        BadName=S("BadName"),
        NoName=S("NoName"),
        NameChars=S("NameChars"),
        BadExt=S("BadExt"),
        NoExt=S("NoExt"),
        ExtChars=S("ExtChars"),
        BadDays=S("BadDays"),
        DaysOrder=S("DaysOrder"),
        BadDay=S("BadDay"),
        DayOrder=S("DayOrder"),
        BadSize=S("BadSize"),
        SizeOrder=S("SizeOrder");
    public static readonly string ColorExample=S("ColorExample"),
        KeepsColor=S("KeepsColor");
    // text the painted row hardly shows (contrast under 3:1) in the light theme, the dark one or both; and the button that
    // gives it black or white text, or whichever reads better in each theme
    public static string LowContrast(bool light,bool dark){
        return S(light && dark?"LowContrastBoth":light?"LowContrastLight":"LowContrastDark");
    }
    public static readonly string UseBlack=S("UseBlack"),UseWhite=S("UseWhite"),UseReadable=S("UseReadable");
    public static string KeepsPrevious(string summary){return F("KeepsPrevious",("summary",summary));}

    // sizes in the largest of KB, MB, GB that divides both ends (a range shares one unit)
    public static int UnitOf(long bytes){return bytes%(1L<<30)==0?2:bytes%(1L<<20)==0?1:0;}
    public static string InUnit(long bytes,int unit){return ((bytes+(1L<<(10*(unit+1)))-1)>>(10*(unit+1))).ToString();}
    // "‘a’", "‘a’ 또는 ‘b’", "‘a’, ‘b’, ‘c’ 중 하나"; "“a” or “b”", "any of “a”, “b”, “c”"
    static string AnyOf(IList<string> q){return q.Count==1?q[0]:q.Count==2?F("AnyOfTwo",("a",q[0]),("b",q[1])):F("AnyOfMany",("list",string.Join(S("Comma"),q)));}
    // "파일만, 이름에 ‘정산’ 또는 ‘결산’ 포함, 확장자 .xlsx 또는 .xls, 30일 안에 수정"; in English the list starts with a capital
    // ("Files only, name contains “invoice” or “receipt”, ..."). The list shows the folder in its tree, so a rule's line
    // there only says when it leaves out the folders inside; elsewhere the folder comes first ("D:\회계 및 하위 폴더, ...").
    // A rule for several folders has a line under each, which shows the others beside its name ("C:\세무에도 적용", Also;
    // WithMore joins the two for the line's tooltip); elsewhere its first folder says it ("D:\회계 및 하위 폴더 외 1곳, ...").
    public static string WithMore(string summary,string more){return more.Length==0?summary:summary.Length==0?more:summary+S("Comma")+more;}
    public static string Summary(Rule r,bool list){return Summary(r,list,r.Subfolders);}
    // sub: in the list, whether the folders inside the folder the line is under count
    public static string Summary(Rule r,bool list,bool sub){
        var parts=new List<string>();
        if(r.Folder.Length>0){
            if(!list)parts.Add(F(r.Subfolders?"SumFolderSub":"SumFolderOnly",("folder",r.Folder))+(r.More.Length>0?" "+MorePlaces(r.More.Length):""));
            else if(!sub)parts.Add(S("SumThisFolder"));
        }
        if(r.Kind>0)parts.Add(S(r.Kind==1?"SumFiles":"SumFolders"));
        string[] words=r.Words();
        if(words.Length>0){
            string v=AnyOf(words.Select(w=>F("Quote",("text",w))).ToList());
            parts.Add(F("SumName"+r.Match,("v",v))+(r.WithExt?S("SumWithExt"):"")+(r.MatchCase?S("SumMatchCase"):""));
        }
        string[] exts=r.Exts.Split('|',StringSplitOptions.RemoveEmptyEntries);
        if(exts.Length>0)parts.Add(F("SumExt",("v",AnyOf(exts.Select(x=>"."+x).ToList()))));
        if(r.Days>0)parts.Add(r.DateMode<2?P("SumDays"+r.DateMode,r.Days,("n",r.Days)):F("SumDays2",("n",r.Days),("m",r.Days2)));
        if(r.From.Length>0 && r.Until.Length>0)parts.Add(F("SumBetween",("from",r.From),("until",r.Until)));
        else if(r.From.Length>0)parts.Add(F("SumFrom",("from",r.From)));
        else if(r.Until.Length>0)parts.Add(F("SumUntil",("until",r.Until)));
        if(r.Size>0){
            int unit=r.SizeMode==2?Math.Min(UnitOf(r.Size),UnitOf(r.Size2)):UnitOf(r.Size);
            parts.Add(F("SumSize"+r.SizeMode,("a",InUnit(r.Size,unit)),("b",InUnit(r.Size2,unit)),("u",Units[unit])));
        }
        // a rule with a folder and no other condition paints everything there
        if(list && r.Folder.Length>0 && r.Word.Length==0 && r.Days==0 && r.From.Length==0 && r.Until.Length==0 && r.Size==0 && r.Kind==0 && r.Exts.Length==0)parts.Add(S("SumAll"));
        string text=string.Join(S("Comma"),parts);
        return list && !Ko && text.Length>0?char.ToUpperInvariant(text[0])+text.Substring(1):text;
    }
}
}
