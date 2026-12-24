using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace FileTintSettings {

// One folder of a rule's, or one excluded folder: a full path as Rule.Folder is written (as written when it is not one),
// and whether the folders inside it count too.
internal readonly record struct Site(string Folder,bool Subfolders);

// One rule's conditions and colours as rules.ini holds them. A condition that is off is empty (Word) or 0 (Days, Size).
// Keys is what Save writes for them, and comparing it tells whether the editor differs from the saved rule.
internal sealed class Rule {
    // Word: the names joined by '|' (no file name has it); any one of them is enough. Match 0: the name contains one,
    // 1: starts with one, 2: is one. WithExt: the names are compared with the extension, not without. MatchCase: capital
    // and small letters differ in them.
    public string Word="", Color="", Text="";
    // the colours in a dark theme: "" Dark for Color and Text there too; "" DarkText with Dark for the theme's text colour
    public string Dark="", DarkText="";
    // Gradient 1 across, 2 down (0 one colour): Color to End, and Dark to DarkEnd ("" with Dark: one colour there). End
    // and DarkEnd stay with the gradient off, for switching it on again
    public string End="", DarkEnd=""; public int Gradient;
    public int Match; public bool WithExt, MatchCase;
    // Exts: extensions without the dot, joined by '|'. Kind 0: files and folders, 1: files only, 2: folders only
    public string Exts=""; public int Kind;
    // DateMode 0: modified within Days days; 1: before (more than Days days ago); 2: between Days and Days2 days ago
    public int Days, Days2, DateMode;
    // in place of Days: modified on or after From, on or before Until (local days, "yyyy-MM-dd"; "" no bound)
    public string From="", Until="";
    // bytes. SizeMode 0: at least Size; 1: at most Size; 2: from Size to Size2
    public long Size, Size2; public int SizeMode;
    // a full path ("" every folder): drive roots as "D:\", other folders without a trailing backslash; Subfolders: the
    // folders inside it too
    public string Folder=""; public bool Subfolders=true;
    // More: the second and later folders (Folder2, Subfolders2, ...; none without Folder), RulesFile.MaxFolders in all.
    // Never changed in place: a copy of the rule shares it
    public Site[] More=new Site[0];
    // Excluded: the folders this rule does not paint in (ExcludeFolder1, ExcludeSubfolders1, ...), RulesFile.MaxFolders at
    // most; the rules after it still may. Not a condition: a rule needs one besides. Never changed in place, as More
    public Site[] Excluded=new Site[0];
    // every folder, the first too; none for a rule for every folder
    public Site[] Sites(){return Folder.Length==0?new Site[0]:new[]{new Site(Folder,Subfolders)}.Concat(More).ToArray();}
    public bool Exists(){return Word.Length>0 || Days>0 || From.Length>0 || Until.Length>0 || Size>0 || Folder.Length>0 || Kind>0 || Exts.Length>0;}
    public string[] Words(){return Word.Split('|',StringSplitOptions.RemoveEmptyEntries);}
    public Rule Copy(){return (Rule)MemberwiseClone();}
    public string Keys(){
        var b=new StringBuilder("Keyword="+Word+"\r\nColor="+Color+"\r\n");
        if(Text.Length>0)b.Append("TextColor="+Text+"\r\n");
        RulesFile.AppendDark(b,Dark,DarkText);
        RulesFile.AppendGradient(b,Gradient,End,Dark,DarkEnd);
        // a range is both keys of its kind (the explorer helper reads them together); one direction is unchanged
        if(Days>0)b.Append(DateMode==0?"ModifiedWithinDays="+Days+"\r\n":DateMode==1?"ModifiedBeforeDays="+Days+"\r\n":
                           "ModifiedBeforeDays="+Days+"\r\nModifiedWithinDays="+Days2+"\r\n");
        if(From.Length>0)b.Append("ModifiedFrom="+From+"\r\n");
        if(Until.Length>0)b.Append("ModifiedUntil="+Until+"\r\n");
        if(Size>0)b.Append(SizeMode==0?"MinSize="+Size+"\r\n":SizeMode==1?"MaxSize="+Size+"\r\n":
                           "MinSize="+Size+"\r\nMaxSize="+Size2+"\r\n");
        if(Folder.Length>0){
            b.Append("Folder="+Folder+"\r\nSubfolders="+(Subfolders?"1":"0")+"\r\n");
            for(int k=0;k<More.Length;k++)b.Append("Folder"+(k+2)+"="+More[k].Folder+"\r\nSubfolders"+(k+2)+"="+(More[k].Subfolders?"1":"0")+"\r\n");
        }
        for(int k=0;k<Excluded.Length;k++)b.Append("ExcludeFolder"+(k+1)+"="+Excluded[k].Folder+"\r\nExcludeSubfolders"+(k+1)+"="+(Excluded[k].Subfolders?"1":"0")+"\r\n");
        // Match and Kind only when not the default (contains, files and folders). Without WithExtension a name with a dot
        // is compared with the extension (rules from before it matched names shown with theirs), so it is written only
        // when the choice differs from that
        if(Word.Length>0 && Match>0)b.Append(Match==1?"Match=start\r\n":"Match=exact\r\n");
        if(Word.Length>0 && WithExt!=Word.Contains('.'))b.Append("WithExtension="+(WithExt?"1":"0")+"\r\n");
        if(Word.Length>0 && MatchCase)b.Append("MatchCase=1\r\n");
        if(Exts.Length>0)b.Append("Extensions="+Exts+"\r\n");
        if(Kind>0)b.Append("Kind="+(Kind==1?"file":"folder")+"\r\n");
        return b.ToString();
    }
}

// An item painted directly ([Item1], [Item2], ... in rules.ini): painted before every rule, or (Skip) not painted by any.
// It is followed by its file number on its drive, as the explorer helper does (docs/context-menu-design.md 1.1, 2.3).
internal sealed class Item {
    public string Path="", Volume="", FileId="", Color="", Text="", Dark="", DarkText=""; public bool Skip; // Dark, DarkText as a rule's
    public string End="", DarkEnd=""; public int Gradient; // as a rule's
    // where it is now (Resolve): empty when it is not there to paint (in the Recycle Bin, another drive under the letter)
    public string Now="";
    public string Where{get{return Now.Length>0?Now:Path;}}
    // where it is written: where it is now, unless that is a path rules.ini cannot hold (longer than 1024 characters),
    // which the explorer helper and this app would not read back: then where it was last known, from where its number
    // still follows it
    public string Stored{get{return Now.Length>0 && RulesFile.ValidFolder(Now)?Now:Path;}}
    public Item Copy(){return (Item)MemberwiseClone();}
    // painted the same (all but where it is): one list of the paint's fields, so one added later is compared everywhere
    public bool SamePaint(Item o){return Color==o.Color && Text==o.Text && Dark==o.Dark && DarkText==o.DarkText && Skip==o.Skip && Gradient==o.Gradient && End==o.End && DarkEnd==o.DarkEnd;}
    public string Keys(){
        var b=new StringBuilder("Path="+Stored+"\r\n");
        if(Volume.Length>0)b.Append("Volume="+Volume+"\r\n");
        if(FileId.Length>0)b.Append("FileId="+FileId+"\r\n");
        if(Color.Length>0)b.Append("Color="+Color+"\r\n");
        if(Text.Length>0)b.Append("TextColor="+Text+"\r\n");
        RulesFile.AppendDark(b,Dark,DarkText);
        RulesFile.AppendGradient(b,Gradient,End,Dark,DarkEnd);
        if(Skip)b.Append("Skip=1\r\n");
        return b.ToString();
    }
}

// rules.ini holds [Rule1], [Rule2], ... in list order; the explorer helper paints a file with the first enabled rule it
// meets. A file from before there were several rules has only [Global]: it is shown as one rule and written as [Rule1]
// at the first change. Then the items painted directly, [Exclude] (the folders the rules for every folder do not paint
// in), and [Menu] (LastColor, the colour last painted directly).
internal static class RulesFile {
    public static readonly string PathName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FileTint","rules.ini");
    public const string DefaultColor="#FFDB6E";
    public const int MaxDays=36500, MaxSizeValue=999999;
    // How many rules and items painted directly there can be: HKEY_CURRENT_USER\Software\FileTint MaxRules (1 to 1000)
    // and MaxItems (1 to 5000), set with "Change limits" under the list; none or another value is the default, 100 and
    // 500. The explorer helper reads as many, and its menu paints no more items than that.
    public const int DefaultMaxRules=100, TopRules=1000, DefaultMaxItems=500, TopItems=5000;
    public static int MaxRules{get{return Limit("MaxRules",DefaultMaxRules,TopRules);}}
    public static int MaxItems{get{return Limit("MaxItems",DefaultMaxItems,TopItems);}}
    static int Limit(string name,int fallback,int top){
        using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\FileTint"))
            return key?.GetValue(name) is int v && v>=1 && v<=top?v:fallback;
    }
    public static void SetLimits(int rules,int items){
        using(var key=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\FileTint")){
            key.SetValue("MaxRules",rules,Microsoft.Win32.RegistryValueKind.DWord);
            key.SetValue("MaxItems",items,Microsoft.Win32.RegistryValueKind.DWord);
        }
    }
    [DllImport("kernel32",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int MultiByteToWideChar(uint page,uint flags,byte[] bytes,int count,[Out] char[] chars,int size);
    [DllImport("advapi32")] static extern bool IsTextUnicode(byte[] bytes,int size,ref int tests);
    [DllImport("user32",CharSet=CharSet.Unicode)]
    static extern uint RegisterWindowMessage(string name);
    [DllImport("user32",CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent,IntPtr previous,string type,string title);
    [DllImport("user32")] static extern bool PostMessage(IntPtr hwnd,uint msg,IntPtr w,IntPtr l);

    public sealed class Entry {public string Name="";public bool Enabled=true;public Rule Rule;}
    // black text on the light default, as the new-rule window and File Explorer's menu give it: the theme's white would
    // hardly show on it in the dark theme
    public static Rule Empty(){return new Rule{Color=DefaultColor,Text=Light(DefaultColor)?"#000000":""};}
    public static bool ValidColor(string value){return Regex.IsMatch(value,@"\A#[0-9a-fA-F]{6}\z");}
    // DarkColor, and DarkTextColor only with it
    public static void AppendDark(StringBuilder b,string dark,string text){
        if(dark.Length==0)return;
        b.Append("DarkColor="+dark+"\r\n");
        if(text.Length>0)b.Append("DarkTextColor="+text+"\r\n");
    }
    // Gradient (absent: one colour), EndColor (kept with the gradient off), DarkEndColor only with DarkColor
    public static void AppendGradient(StringBuilder b,int gradient,string end,string dark,string darkEnd){
        if(gradient>0)b.Append("Gradient="+(gradient==1?"horizontal":"vertical")+"\r\n");
        if(end.Length>0)b.Append("EndColor="+end+"\r\n");
        if(dark.Length>0 && darkEnd.Length>0)b.Append("DarkEndColor="+darkEnd+"\r\n");
    }
    // Gradient as the explorer helper reads it (1 horizontal, 2 vertical, 0 absent; -1 another value), and whether it
    // and its colours are valid: EndColor with it, DarkEndColor (when there) with it and DarkColor. End and DarkEnd that
    // are not valid are left out
    static bool ReadGradient(Profile file,string section,string dark,out int gradient,out string end,out string darkEnd){
        string g=Read(file,section,"Gradient");
        gradient=g.Length==0?0:g=="horizontal"?1:g=="vertical"?2:-1;
        end=Read(file,section,"EndColor").ToUpperInvariant();darkEnd=Read(file,section,"DarkEndColor").ToUpperInvariant();
        bool ok=gradient==0 || gradient>0 && ValidColor(end) && (dark.Length==0 || darkEnd.Length==0 || ValidColor(darkEnd));
        if(!ValidColor(end))end="";
        if(!ValidColor(darkEnd))darkEnd="";
        if(!ok)gradient=0;
        return ok;
    }
    // a day as ModifiedFrom and ModifiedUntil hold it, as the explorer helper reads it: yyyy-MM-dd, from the year 1601 on
    public static bool ValidDate(string value){
        return DateTime.TryParseExact(value,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out DateTime d) &&
               Regex.IsMatch(value,@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}\z") && d.Year>=1601;
    }
    public static long Whole(string value){return Regex.IsMatch(value,@"\A[0-9]{1,16}\z")?long.Parse(value):-1;} // 999999 GB has 16 digits
    public const int MaxFolder=1024;
    // folders a rule can have (Folder, Folder2, ... Folder20), and excluded folders ([Exclude] Folder1 to Folder50)
    public const int MaxFolders=20, MaxExcluded=50;
    // A full path as the explorer helper takes it: "D:\..." or "\\server\share\...", at most 1024 characters, one trailing
    // backslash allowed, no empty, "." or ".." part, and none of the characters Windows does not allow in a path.
    public static bool ValidFolder(string path){
        if(path.Length==0 || path.Length>MaxFolder)return false;
        if(path.Length==2 && path[1]==':')return false; // "D:" is the drive's current folder; its root is "D:\"
        string p=path.EndsWith("\\")?path.Substring(0,path.Length-1):path;
        int at;
        if(p.Length>=2 && char.IsAsciiLetter(p[0]) && p[1]==':'){
            if(p.Length>2 && p[2]!='\\')return false; // "D:folder" is relative to the drive's current folder
            at=2;
        }else if(p.Length>2 && p[0]=='\\' && p[1]=='\\'){
            int server=p.IndexOf('\\',2);
            if(server<0 || server+1>=p.Length)return false; // a server without a share
            at=1;
        }else return false;
        for(int start=at+1;start<=p.Length;){
            int end=p.IndexOf('\\',start);if(end<0)end=p.Length;
            string part=p.Substring(start,end-start);
            if(part.Length==0 || part=="." || part==".." || part.IndexOfAny("<>:\"/|?*".ToCharArray())>=0)return false;
            foreach(char c in part)if(c<32)return false;
            start=end+1;
        }
        return true;
    }
    // how a valid folder is saved: a drive root as "D:\", any other folder without a trailing backslash
    public static string FolderKey(string path){
        string p=path.EndsWith("\\")?path.Substring(0,path.Length-1):path;
        return p.Length==2 && p[1]==':'?p+"\\":p;
    }
    // rules.ini read once and taken apart as GetPrivateProfileString and GetPrivateProfileSection read it (the explorer
    // helper's Profile does the same), instead of the whole file read again for each key: UTF-16 (without its byte
    // order mark) when IsTextUnicode with every test takes it for that, as they decide, else the ANSI code page (a UTF-8
    // mark is then text in the first line). Lines end at CR or LF. A line that starts with '[' starts a section, named
    // up to ']'; only the first section of a name counts, and in it the first "key=value" line of a key. Lines, names,
    // keys and values without the characters up to the space around them (tabs, control characters, NUL), a value
    // without one pair of like quotes around it.
    sealed class Profile {
        readonly Dictionary<string,List<string>> sections=new Dictionary<string,List<string>>(StringComparer.OrdinalIgnoreCase);
        static string Trim(string t){int a=0,b=t.Length;while(a<b && t[a]<=' ')a++;while(b>a && t[b-1]<=' ')b--;return t.Substring(a,b-a);}
        public Profile(byte[] bytes){
            string text;
            int tests=-1;
            if(IsTextUnicode(bytes,bytes.Length,ref tests)){
                var units=MemoryMarshal.Cast<byte,char>(bytes.AsSpan(0,bytes.Length&~1));
                text=new string(units.Length>0 && units[0]=='\uFEFF'?units.Slice(1):units);
            }else{
                int n=bytes.Length>0?MultiByteToWideChar(0,0,bytes,bytes.Length,null,0):0;
                var chars=new char[Math.Max(n,0)];
                if(n>0)MultiByteToWideChar(0,0,bytes,bytes.Length,chars,n);
                text=new string(chars);
            }
            List<string> at=null;
            foreach(string raw in text.Split('\r','\n')){
                string line=Trim(raw);
                if(line.Length==0)continue;
                if(line[0]=='['){
                    int close=line.IndexOf(']');
                    string name=Trim(close<0?line.Substring(1):line.Substring(1,close-1));
                    if(sections.ContainsKey(name))at=null;else sections[name]=at=new List<string>();
                }
                else at?.Add(line);
            }
        }
        // as GetPrivateProfileSection(section,...)!=0: the section has a line that is not a comment (';')
        public bool Listed(string section){return sections.TryGetValue(section,out var lines) && lines.Exists(l=>l[0]!=';');}
        // a listed section's lines, comments too
        public List<string> Lines(string section){return sections[section];}
        // as GetPrivateProfileString(section,key,"",value,size,file) into a StringBuilder: the value cut to size-1
        // characters, then at a NUL in it; "" when absent
        public string Get(string section,string key,int size){
            if(sections.TryGetValue(section,out var lines))foreach(string line in lines){
                int eq=line.IndexOf('=');
                if(eq<0 || !string.Equals(Trim(line.Substring(0,eq)),key,StringComparison.OrdinalIgnoreCase))continue;
                return Value(line.Substring(eq+1),size);
            }
            return "";
        }
        // what Get gives for a line with this text after the =
        public static string Value(string text,int size){
            string value=Trim(text);
            if(value.Length>=2 && (value[0]=='"' || value[0]=='\'') && value[value.Length-1]==value[0])value=value.Substring(1,value.Length-2);
            if(value.Length>=size)value=value.Substring(0,size-1);
            int nul=value.IndexOf('\0');
            return nul<0?value:value.Substring(0,nul);
        }
        // the key's value as the line has it (quotes kept, not cut); "" when absent
        public string Raw(string section,string key){
            if(sections.TryGetValue(section,out var lines))foreach(string line in lines){
                int eq=line.IndexOf('=');
                if(eq>=0 && string.Equals(Trim(line.Substring(0,eq)),key,StringComparison.OrdinalIgnoreCase))return Trim(line.Substring(eq+1));
            }
            return "";
        }
    }
    // file: rules.ini as ReadAll read it
    static string Read(Profile file,string section,string key,int size=258){return file.Get(section,key,size);}
    // a section with keys
    static bool Present(Profile file,string section){return file.Listed(section);}
    // a whole-number key as the explorer helper reads it: 0 when absent or empty, the value within [1,max], -1 otherwise
    static long Key(Profile file,string section,string key,long max){
        string text=Read(file,section,key);
        if(text.Length==0)return 0;
        long v=Whole(text);
        return v>=1 && v<=max?v:-1;
    }
    // on: false for a rule the explorer helper leaves out (Enabled other than absent or 1, a malformed condition, a range
    // that holds nothing, a keyword or extensions over 255 characters, a folder that is not a full path, a background colour
    // that is not #RRGGBB), so that saving the list keeps it switched off instead of
    // turning it into a rule File Explorer paints with
    static Rule ReadRule(Profile file,string section,out bool on){
        var r=new Rule{Word=Read(file,section,"Keyword"),Color=Read(file,section,"Color").ToUpperInvariant(),Text=Read(file,section,"TextColor").ToUpperInvariant()};
        if(!ValidColor(r.Text))r.Text="";
        // DarkTextColor counts only with DarkColor, and one that is not valid is left out as TextColor is
        r.Dark=Read(file,section,"DarkColor").ToUpperInvariant();r.DarkText=Read(file,section,"DarkTextColor").ToUpperInvariant();
        if(r.Dark.Length==0 || !ValidColor(r.DarkText))r.DarkText="";
        long within=Key(file,section,"ModifiedWithinDays",MaxDays),before=Key(file,section,"ModifiedBeforeDays",MaxDays);
        // days of the month: from and until, both included; with a number of days, or a later from than until, not valid
        string from=Read(file,section,"ModifiedFrom"),until=Read(file,section,"ModifiedUntil");
        bool dates=from.Length>0 || until.Length>0;
        bool datesOk=(from.Length==0 || ValidDate(from)) && (until.Length==0 || ValidDate(until)) &&
                     !(from.Length>0 && until.Length>0 && string.CompareOrdinal(from,until)>0) && !(dates && (within!=0 || before!=0));
        long min=Key(file,section,"MinSize",1L<<50),max=Key(file,section,"MaxSize",1L<<50);
        string enabled=Read(file,section,"Enabled");
        // a folder that is not a full path stays as written, so the editor shows it to be fixed; Subfolders counts only
        // with a folder: absent or 1 on, 0 off
        r.Folder=Read(file,section,"Folder",MaxFolder+2);
        string sub=r.Folder.Length>0?Read(file,section,"Subfolders"):"";
        bool folderOk=r.Folder.Length==0 || ValidFolder(r.Folder) && (sub.Length==0 || sub=="0" || sub=="1");
        if(r.Folder.Length>0 && ValidFolder(r.Folder))r.Folder=FolderKey(r.Folder);
        r.Subfolders=sub!="0";
        // the second and later folders, read as the first is, up to the first number without one; one that is not valid
        // switches the rule off as the first does
        var more=new List<Site>();
        for(int k=2;r.Folder.Length>0 && k<=MaxFolders;k++){
            string f=Read(file,section,"Folder"+k,MaxFolder+2);
            if(f.Length==0)break;
            string s=Read(file,section,"Subfolders"+k);
            folderOk&=ValidFolder(f) && (s.Length==0 || s=="0" || s=="1");
            more.Add(new Site(ValidFolder(f)?FolderKey(f):f,s!="0"));
        }
        r.More=more.ToArray();
        // the folders the rule does not paint in, read as its folders are, from ExcludeFolder1 up to the first number
        // without one, with or without folders of its own
        var skipped=new List<Site>();
        for(int k=1;k<=MaxFolders;k++){
            string f=Read(file,section,"ExcludeFolder"+k,MaxFolder+2);
            if(f.Length==0)break;
            string s=Read(file,section,"ExcludeSubfolders"+k);
            folderOk&=ValidFolder(f) && (s.Length==0 || s=="0" || s=="1");
            skipped.Add(new Site(ValidFolder(f)?FolderKey(f):f,s!="0"));
        }
        r.Excluded=skipped.ToArray();
        // Match start or exact (absent: contains), Kind file or folder (absent: both), WithExtension 0 or 1, as the
        // explorer helper reads them: a rule from before WithExtension compares a name with a dot (".pdf") with the
        // extension, so the editor shows "Include the extension" on for it. MatchCase 0 or 1 (absent: 0)
        string match=Read(file,section,"Match"),kind=Read(file,section,"Kind"),whole=Read(file,section,"WithExtension"),cased=Read(file,section,"MatchCase");
        r.Match=match=="start"?1:match=="exact"?2:0;
        r.Kind=kind=="file"?1:kind=="folder"?2:0;
        r.WithExt=whole.Length==0?r.Word.Contains('.'):whole=="1";
        r.MatchCase=cased=="1";
        // extensions as the helper reads them: without leading dots, empty ones left out. A list of names or extensions
        // with nothing in it ("|") is not valid
        string exts=Read(file,section,"Extensions");
        r.Exts=string.Join("|",Array.FindAll(Array.ConvertAll(exts.Split('|'),x=>x.TrimStart('.')),x=>x.Length>0));
        bool choicesOk=(match.Length==0 || match=="contains" || r.Match>0) && (kind.Length==0 || kind=="any" || r.Kind>0) &&
                       (whole.Length==0 || whole=="0" || whole=="1") && (cased.Length==0 || cased=="0" || cased=="1") && exts.Length<=255 &&
                       (r.Word.Length==0 || r.Words().Length>0) && (exts.Length==0 || r.Exts.Length>0);
        on=(enabled.Length==0 || enabled=="1") && r.Word.Length<=255 && within>=0 && before>=0 && min>=0 && max>=0 &&
           !(within>0 && before>0 && before>=within) && !(min>0 && max>0 && min>max) && folderOk && choicesOk && datesOk;
        // the editor shows days of the month in place of a number of days
        if(dates){if(ValidDate(from))r.From=from;if(ValidDate(until))r.Until=until;}
        else if(within>0 && before>0 && before<within){r.Days=(int)before;r.Days2=(int)within;r.DateMode=2;}
        else if(within>0)r.Days=(int)within;
        else if(before>0){r.Days=(int)before;r.DateMode=1;}
        // the helper reads MinSize equal to MaxSize as that one size
        if(min>0 && max>0 && min<=max){r.Size=min;r.Size2=max;r.SizeMode=2;}
        else if(min>0)r.Size=min;else if(max>0){r.Size=max;r.SizeMode=1;}
        // a colour the explorer helper cannot read either: the rule keeps its name and conditions, switched off with the
        // default colour, so saving the list does not lose them
        if(!ValidColor(r.Color)){r.Color=DefaultColor;on=false;}
        if(r.Dark.Length>0 && !ValidColor(r.Dark)){r.Dark="";on=false;}
        if(!ReadGradient(file,section,r.Dark,out r.Gradient,out r.End,out r.DarkEnd))on=false;
        return r;
    }
    static List<Entry> Load(Profile file,string newName){
        var list=new List<Entry>();
        bool on;
        if(!Present(file,"Rule1")){
            if(Present(file,"Global")){var g=ReadRule(file,"Global",out on);list.Add(new Entry{Name=newName,Enabled=on,Rule=g});}
            return list;
        }
        for(int i=1,max=MaxRules;i<=max && Present(file,"Rule"+i);i++){
            var r=ReadRule(file,"Rule"+i,out on);
            list.Add(new Entry{Name=Read(file,"Rule"+i,"Name"),Enabled=on,Rule=r});
        }
        return list;
    }
    static bool Hex(string value,int digits){return Regex.IsMatch(value,@"\A[0-9a-fA-F]{"+digits+@"}\z");}
    // The items painted directly, as the explorer helper reads them: one that is malformed is left out (and its [ItemN]
    // counted in sections all the same).
    static List<Item> LoadItems(Profile file,out int sections){
        var list=new List<Item>();
        sections=0;
        for(int i=1,max=MaxItems;i<=max && Present(file,"Item"+i);i++){
            sections=i;
            string section="Item"+i,skip=Read(file,section,"Skip");
            var it=new Item{Path=Read(file,section,"Path",MaxFolder+2),Volume=Read(file,section,"Volume").ToUpperInvariant(),FileId=Read(file,section,"FileId").ToUpperInvariant(),
                            Color=Read(file,section,"Color").ToUpperInvariant(),Text=Read(file,section,"TextColor").ToUpperInvariant(),Skip=skip=="1",
                            Dark=Read(file,section,"DarkColor").ToUpperInvariant(),DarkText=Read(file,section,"DarkTextColor").ToUpperInvariant()};
            bool ok=ValidFolder(it.Path) && !it.Path.EndsWith("\\") && (skip.Length==0 || skip=="0" || it.Skip) && (it.Skip || it.Color.Length>0) &&
                    (it.Color.Length==0 || ValidColor(it.Color)) && (it.Text.Length==0 || ValidColor(it.Text)) &&
                    (it.Dark.Length==0 || ValidColor(it.Dark)) && (it.Dark.Length==0 || it.DarkText.Length==0 || ValidColor(it.DarkText)) &&
                    (it.Volume.Length==0 || Hex(it.Volume,8)) && (it.FileId.Length==0 || Hex(it.FileId,32)) &&
                    ReadGradient(file,section,it.Dark,out it.Gradient,out it.End,out it.DarkEnd);
            if(it.Dark.Length==0)it.DarkText=""; // counts only with DarkColor
            if(ok)list.Add(it);
        }
        return list;
    }
    // The [RuleN] or [ItemN] after the read ones, when the limit stopped the reading: the explorer helper leaves them out,
    // and saving keeps their lines as written, after the others.
    static List<List<string>> Past(Profile file,string prefix,int read){
        var list=new List<List<string>>();
        for(int i=read+1;Present(file,prefix+i);i++)list.Add(file.Lines(prefix+i));
        return list;
    }
    // [Menu] LastColor: the colour last painted directly; empty when there is none
    static string LoadLastColor(Profile file){string c=Read(file,"Menu","LastColor").ToUpperInvariant();return ValidColor(c)?c:"";}
    // [Exclude] Folder1, Subfolders1, Folder2, ...: the folders the rules for every folder do not paint in, read up to the
    // first number without one (MaxExcluded at most). One that is not a full path stays as written, to be fixed in the
    // editor (the explorer helper leaves it out). odd: those whose Subfolders is not empty, 0 or 1, as written (folder,
    // Subfolders): the explorer helper leaves them out too, and they are not among the folders, so that no change to the
    // others makes one of them count.
    static List<Site> LoadExcluded(Profile file,List<string[]> odd){
        var list=new List<Site>();
        for(int k=1;k<=MaxExcluded;k++){
            string f=Read(file,"Exclude","Folder"+k,MaxFolder+2);
            if(f.Length==0)break;
            string s=Read(file,"Exclude","Subfolders"+k);
            if(s.Length>0 && s!="0" && s!="1")odd.Add(new[]{file.Raw("Exclude","Folder"+k),file.Raw("Exclude","Subfolders"+k)});
            else list.Add(new Site(ValidFolder(f)?FolderKey(f):f,s!="0"));
        }
        return list;
    }
    // [Exclude]'s lines that LoadExcluded does not take, having read `read` folders: comments, other keys, and the FolderN
    // and SubfoldersN after the first number without a folder or past MaxExcluded. A save writes them again after its own
    // lines (ExcludeShift). A second line of a key that was read is not among them, as File Explorer's menu drops it.
    public static List<string> ExcludeRest(IList<string> lines,int read){
        var taken=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for(int k=1;k<=read;k++){taken.Add("Folder"+k);taken.Add("Subfolders"+k);}
        return lines.Where(l=>{int eq=l.IndexOf('=');return eq<0 || l[0]==';' || !taken.Contains(l.Substring(0,eq).Trim());}).ToList();
    }
    // Those lines for a save that writes `by` more folders than the `read` that were read, as File Explorer's menu leaves
    // them when it adds a folder: a FolderN or SubfoldersN of the first number without a folder goes (the new folder's
    // lines take its place), and each of a later number takes the number that much higher, so that the number after the
    // last folder written stays without one and none of them comes to be read. Only the number changes in its line. The
    // key ends where the file's reading ends it (characters up to the space).
    public static List<string> ExcludeShift(IList<string> rest,int read,int by){
        if(by<=0)return rest.ToList();
        var lines=new List<string>();
        foreach(string l in rest){
            var m=Regex.Match(l,@"^([\x00-\x20]*(?:Folder|Subfolders))([1-9][0-9]*)([\x00-\x20]*=)",RegexOptions.IgnoreCase);
            if(!m.Success){lines.Add(l);continue;}
            var number=System.Numerics.BigInteger.Parse(m.Groups[2].Value);
            if(number!=read+1)lines.Add(m.Groups[1].Value+(number+by)+m.Groups[3].Value+l.Substring(m.Length));
        }
        return lines;
    }
    // [Exclude]'s lines for these folders, then those kept as written (odd), which take the numbers after them
    public static List<string> ExcludeLines(IList<Site> list,IList<string[]> odd){
        var lines=new List<string>();
        for(int k=0;k<list.Count;k++){lines.Add("Folder"+(k+1)+"="+list[k].Folder);lines.Add("Subfolders"+(k+1)+"="+(list[k].Subfolders?"1":"0"));}
        for(int k=0;k<odd.Count;k++){lines.Add("Folder"+(list.Count+k+1)+"="+odd[k][0]);lines.Add("Subfolders"+(list.Count+k+1)+"="+odd[k][1]);}
        return lines;
    }

    // One at a time: the settings app, its new-rule window and File Explorer's menu (the explorer helper's RulesLock)
    // hold this lock while they read rules.ini, change it and write it back, so none writes over a change it has not
    // read. Waits up to 2 s. One that cannot be opened (made by a program with more rights) counts as not had: whether
    // another is writing cannot be told.
    const string LockName=@"Local\FileTint.Rules";
    public static TResult Locked<TResult>(Func<TResult> act){
        Mutex m;bool held=false;
        try{m=new Mutex(false,LockName);}catch(UnauthorizedAccessException){throw new IOException(T.RulesBusy);}
        try{
            try{held=m.WaitOne(2000);}catch(AbandonedMutexException){held=true;} // its holder ended: the file is whole (written by replacing)
            if(!held)throw new IOException(T.RulesBusy);
            return act();
        }finally{if(held)m.ReleaseMutex();m.Dispose();}
    }
    public static void Locked(Action act){Locked(()=>{act();return true;});}

    // rules.ini at one moment: the rules in order, the items painted directly and LastColor
    // ItemSections: the [ItemN] read, a malformed one too (a lower item limit would leave out the last of them)
    // PastRules, PastItems: the lines of the [RuleN] and [ItemN] past the limits
    // Exclude: [Exclude]'s folders; ExcludeLines: its lines, which a save writes again as they are when this window did not
    // change the folders; ExcludeRest: those of its lines that are not read (see RulesFile.ExcludeRest)
    public sealed class Snapshot {public List<Entry> Rules=new List<Entry>();public List<Item> Items=new List<Item>();public string Last="";public int ItemSections;
                                  public List<List<string>> PastRules=new List<List<string>>(),PastItems=new List<List<string>>();
                                  public List<Site> Exclude=new List<Site>();public List<string> ExcludeLines=new List<string>();
                                  public List<string[]> ExcludeOdd=new List<string[]>(); // see LoadExcluded
                                  public List<string> ExcludeRest=new List<string>();}
    // Reads rules.ini in one go (under the lock) and takes it apart as the explorer helper does. No file: nothing in it.
    // A file that is there but cannot be read throws, after 5 tries over half a second, instead of reading as empty.
    public static Snapshot ReadAll(string newName){
        byte[] bytes=null;
        for(int attempt=0;bytes==null;attempt++){
            try{bytes=File.ReadAllBytes(PathName);}
            catch(FileNotFoundException){return new Snapshot();}
            catch(DirectoryNotFoundException){return new Snapshot();}
            catch(Exception e) when(e is IOException || e is UnauthorizedAccessException){if(attempt>=4)throw;Thread.Sleep(100);}
        }
        var file=new Profile(bytes);
        var rules=Load(file,newName);
        var items=LoadItems(file,out int sections);
        var odd=new List<string[]>();
        var excluded=LoadExcluded(file,odd);
        var excludeLines=Present(file,"Exclude")?file.Lines("Exclude").ToList():new List<string>();
        return new Snapshot{Rules=rules,Items=items,Last=LoadLastColor(file),ItemSections=sections,
                            PastRules=Past(file,"Rule",Present(file,"Rule1")?rules.Count:0),PastItems=Past(file,"Item",sections),
                            Exclude=excluded,ExcludeOdd=odd,ExcludeLines=excludeLines,ExcludeRest=ExcludeRest(excludeLines,excluded.Count+odd.Count)};
    }
    // Black text reads better than white on this colour (as the File Explorer menu decides): then the menu and the app
    // paint with black text, else with the theme's
    public static bool Light(string hex){
        int c=Convert.ToInt32(hex.Substring(1),16);
        double Linear(int v){double x=v/255.0;return x<=0.04045?x/12.92:Math.Pow((x+0.055)/1.055,2.4);}
        return 0.2126*Linear(c>>16&255)+0.7152*Linear(c>>8&255)+0.0722*Linear(c&255)>0.179;
    }
    // a rule's name as it is read back once Write has written it (no spaces at its ends, no quotes around it): the name the
    // settings app keeps, so that what it wrote is found again in the file and not taken for a rule added elsewhere
    public static string NameAsRead(string name){return Profile.Value(Regex.Replace(name,@"[\r\n\0]"," "),258);}
    // Writes the rules in order, then pastRules, the items, then pastItems (the lines of those past the limits, as ReadAll
    // read them: one moves up when there is room), [Exclude] with the lines exclude and LastColor (no rules, items or
    // excluded folders: the file is deleted); call it under the lock, then Announce. Throws when the file cannot be
    // written.
    public static void Write(IList<Entry> rules,IList<Item> items,string lastColor,IList<List<string>> pastRules,IList<List<string>> pastItems,IList<string> exclude){
        string dir=Path.GetDirectoryName(PathName);
        string temp=Path.Combine(dir,Guid.NewGuid()+".tmp");
        try {
            Directory.CreateDirectory(dir);
            if(rules.Count+pastRules.Count==0 && items.Count+pastItems.Count==0 && exclude.Count==0)File.Delete(PathName);
            else {
                var b=new StringBuilder();
                for(int i=0;i<rules.Count;i++)
                    b.Append("[Rule"+(i+1)+"]\r\nName="+Regex.Replace(rules[i].Name,@"[\r\n\0]"," ")+"\r\nEnabled="+(rules[i].Enabled?"1":"0")+"\r\n"+rules[i].Rule.Keys());
                for(int i=0;i<pastRules.Count;i++)b.Append("[Rule"+(rules.Count+i+1)+"]\r\n"+string.Join("\r\n",pastRules[i])+"\r\n");
                for(int i=0;i<items.Count;i++)b.Append("[Item"+(i+1)+"]\r\n"+items[i].Keys());
                for(int i=0;i<pastItems.Count;i++)b.Append("[Item"+(items.Count+i+1)+"]\r\n"+string.Join("\r\n",pastItems[i])+"\r\n");
                if(exclude.Count>0)b.Append("[Exclude]\r\n"+string.Join("\r\n",exclude)+"\r\n");
                if(ValidColor(lastColor))b.Append("[Menu]\r\nLastColor="+lastColor+"\r\n");
                File.WriteAllText(temp,b.ToString(),Encoding.Unicode);
                if(File.Exists(PathName))File.Replace(temp,PathName,null);else File.Move(temp,PathName);
            }
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    // tells File Explorer windows (and, with settingsToo, the settings app's window) to read rules.ini again
    public static void Announce(bool settingsToo){
        uint message=RegisterWindowMessage("FileTint.GlobalRuleChanged.v1");
        IntPtr hwnd=IntPtr.Zero;
        while((hwnd=FindWindowEx(IntPtr.Zero,hwnd,"CabinetWClass",null))!=IntPtr.Zero)
            PostMessage(hwnd,message,IntPtr.Zero,IntPtr.Zero);
        if(!settingsToo)return;
        foreach(var settings in Program.Marked(Program.SettingsMark))PostMessage(settings,message,IntPtr.Zero,IntPtr.Zero);
    }

    // The new-rule window's rule while it is open: the explorer helper paints with it after the other rules of its folder.
    public static readonly string PreviewName=Path.Combine(Path.GetDirectoryName(PathName),"preview.ini");
    public static void SavePreview(string name,Rule rule){
        string dir=Path.GetDirectoryName(PreviewName),temp=Path.Combine(dir,Guid.NewGuid()+".tmp");
        try{
            Directory.CreateDirectory(dir);
            File.WriteAllText(temp,"[Rule1]\r\nName="+Regex.Replace(name,@"[\r\n\0]"," ")+"\r\nEnabled=1\r\n"+rule.Keys(),Encoding.Unicode);
            if(File.Exists(PreviewName))File.Replace(temp,PreviewName,null);else File.Move(temp,PreviewName);
        }finally{if(File.Exists(temp))File.Delete(temp);}
        Announce(false);
    }
    public static void DeletePreview(){
        if(!File.Exists(PreviewName))return;
        File.Delete(PreviewName);
        Announce(false);
    }

    // ---- following items by their file number (as the explorer helper's resolveItems and the menu's identify)
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name,uint access,uint share,IntPtr security,uint disposition,uint flags,IntPtr template);
    [StructLayout(LayoutKind.Sequential)] struct FileIdDescriptor {public uint Size;public int Type;public Guid Id;}
    [DllImport("kernel32",SetLastError=true)]
    static extern Microsoft.Win32.SafeHandles.SafeFileHandle OpenFileById(Microsoft.Win32.SafeHandles.SafeFileHandle volume,ref FileIdDescriptor id,uint access,uint share,IntPtr security,uint flags);
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern uint GetFinalPathNameByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file,StringBuilder path,uint size,uint flags);
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool GetVolumeInformation(string root,StringBuilder name,uint nameSize,out uint serial,out uint length,out uint flags,StringBuilder system,uint systemSize);
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool GetVolumeInformationByHandleW(Microsoft.Win32.SafeHandles.SafeFileHandle file,StringBuilder name,uint nameSize,out uint serial,out uint length,out uint flags,StringBuilder system,uint systemSize);
    [StructLayout(LayoutKind.Sequential)] struct FileIdInfo {public ulong Volume;public Guid Id;}
    [DllImport("kernel32",SetLastError=true)]
    static extern bool GetFileInformationByHandleEx(Microsoft.Win32.SafeHandles.SafeFileHandle file,int type,out FileIdInfo info,uint size);
    [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern uint GetDriveType(string root);
    [DllImport("kernel32")] internal static extern bool SetThreadErrorMode(uint mode,out uint old);
    const uint ReadAttributes=0x80,ShareAll=7,OpenExisting=3,BackupSemantics=0x02000000;
    // the drive of a path: "D:", or "\\server\share"
    public static string RootOf(string path){
        if(path.Length>=2 && path[1]==':')return path.Substring(0,2);
        if(path.StartsWith("\\\\")){
            int server=path.IndexOf('\\',2);if(server<0)return "";
            int share=path.IndexOf('\\',server+1);return share<0?path:path.Substring(0,share);
        }
        return "";
    }
    // a drive letter on this PC's own disks (fixed, removable, RAM): only there items are followed
    public static bool LocalDrive(string root){uint t=root.Length==2?GetDriveType(root+"\\"):0;return t==2 || t==3 || t==6;}
    // the file system of a drive on this PC ("NTFS", "exFAT"), or empty
    public static string FileSystem(string root){
        var system=new StringBuilder(64);
        return LocalDrive(root) && GetVolumeInformation(root+"\\",null,0,out _,out _,out _,system,64)?system.ToString():"";
    }
    static string HexOf(byte[] bytes){var b=new StringBuilder();foreach(byte x in bytes)b.Append(x.ToString("X2"));return b.ToString();}
    // Volume and FileId of an item's path: only on this PC's own disks, not on FAT or exFAT (a file's number there can
    // change when it is renamed), nor below a folder another drive is mounted on.
    public static void Identify(Item it){
        it.Volume=it.FileId="";
        string root=RootOf(it.Path);
        if(!LocalDrive(root) || !GetVolumeInformation(root+"\\",null,0,out uint rootSerial,out _,out _,null,0))return;
        using(var h=CreateFile(it.Path,ReadAttributes,ShareAll,IntPtr.Zero,OpenExisting,BackupSemantics,IntPtr.Zero)){
            var system=new StringBuilder(64);
            if(h.IsInvalid || !GetVolumeInformationByHandleW(h,null,0,out uint serial,out _,out _,system,64) || serial!=rootSerial)return;
            it.Volume=serial.ToString("X8");
            string fs=system.ToString();
            if(!fs.StartsWith("FAT",StringComparison.OrdinalIgnoreCase) && !fs.Equals("exFAT",StringComparison.OrdinalIgnoreCase) &&
               GetFileInformationByHandleEx(h,18,out FileIdInfo info,24))it.FileId=HexOf(info.Id.ToByteArray());
        }
    }
    // Where each item is now (Now): by its file number when it has one, else (or when the number is gone) at its path; in
    // the Recycle Bin, or on a drive whose serial number is not the item's, nowhere. Reads no file's contents.
    public static void Resolve(IList<Item> items){
        var serials=new Dictionary<string,uint?>(StringComparer.OrdinalIgnoreCase);
        var roots=new Dictionary<string,Microsoft.Win32.SafeHandles.SafeFileHandle>(StringComparer.OrdinalIgnoreCase);
        SetThreadErrorMode(1,out uint old); // an empty card reader fails, without asking for a disk
        try{
            foreach(var it in items){
                it.Now="";
                string root=RootOf(it.Path);
                bool local=LocalDrive(root);
                if(local && !serials.ContainsKey(root))serials[root]=GetVolumeInformation(root+"\\",null,0,out uint s,out _,out _,null,0)?s:(uint?)null;
                uint volume=it.Volume.Length>0?Convert.ToUInt32(it.Volume,16):0;
                if(local && volume!=0 && serials[root]!=volume)continue;
                if(local && it.FileId.Length>0){
                    if(!roots.ContainsKey(root))roots[root]=CreateFile(root+"\\",ReadAttributes,ShareAll,IntPtr.Zero,OpenExisting,BackupSemantics,IntPtr.Zero);
                    var bytes=new byte[16];
                    for(int i=0;i<16;i++)bytes[i]=Convert.ToByte(it.FileId.Substring(i*2,2),16);
                    var id=new FileIdDescriptor{Size=24,Type=2,Id=new Guid(bytes)};
                    if(!roots[root].IsInvalid)using(var h=OpenFileById(roots[root],ref id,ReadAttributes,ShareAll,IntPtr.Zero,BackupSemantics)){
                        var found=new StringBuilder(1100);
                        uint n=h.IsInvalid?0:GetFinalPathNameByHandle(h,found,(uint)found.Capacity,0);
                        if(n>0 && n<found.Capacity){
                            string now=found.ToString();
                            if(now.StartsWith("\\\\?\\"))now=now.Substring(4);
                            if(!now.StartsWith(root+"\\$Recycle.Bin\\",StringComparison.OrdinalIgnoreCase))it.Now=now;
                            continue;
                        }
                    }
                }
                it.Now=it.Path;
            }
        }finally{
            SetThreadErrorMode(old,out _);
            foreach(var h in roots.Values)h.Dispose();
        }
    }
}
}
