// FileTint's File Explorer helper (a Browser Helper Object): paints the rows of files that match the saved rules.
#include <windows.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <commctrl.h>
#include <uiautomation.h>
#include <propsys.h>
#include <exdisp.h>
#include <shlguid.h>
#include <wrl/client.h>
using Microsoft::WRL::ComPtr;
#include <cstdio>
#include <cstdarg>
#include <cstddef>
#include <cstdint>
#include <string>
#include <set>
#include <map>
#include <vector>
#include <algorithm>
#include <cmath>
#pragma comment(lib,"advapi32.lib") // IsTextUnicode (Profile); the build scripts do not list it

// Guard-test builds break one assumption on purpose to show the self-checks refuse it
// (build.cmd /DGUARD_TEST_NAME, /DGUARD_TEST_LISTENER_ORDER, /DGUARD_TEST_FAULT, /DGUARD_TEST_LATE_FAULT, /DGUARD_TEST_ITEM).
#if defined(GUARD_TEST_NAME)
#define GUARD_NOTE ", guard test: names read from the wrong element"
#elif defined(GUARD_TEST_LISTENER_ORDER)
#define GUARD_NOTE ", guard test: listener slots swapped"
#elif defined(GUARD_TEST_FAULT)
#define GUARD_NOTE ", guard test: forced access violation"
#elif defined(GUARD_TEST_LATE_FAULT)
#define GUARD_NOTE ", guard test: forced access violation after painting (fault.flag in the log folder)"
#elif defined(GUARD_TEST_ITEM)
#define GUARD_NOTE ", guard test: every name indexed to the next view item"
#else
#define GUARD_NOTE ""
#endif

const CLSID FileTintClsid={0xdb8575e6,0x4ba4,0x4121,{0xb1,0xae,0x32,0x4f,0x86,0x79,0x23,0xa1}};
// Conditions are ANDed. An empty keyword is no name condition; a rule needs at least one condition.
struct GlobalRule {
    std::wstring keyword;            // Keyword as written: the names joined by '|', a character no file name has
    std::vector<std::wstring> words; // the names; any one of them meets the name condition
    int match = 0;                   // Match: 0 the name contains a word (absent), 1 starts with it (start), 2 is it (exact)
    bool withExtension = false;      // WithExtension: 1 compares the name with its extension rather than without
    bool matchCase = false;          // MatchCase: 1 tells capital letters from small ones in names (absent or 0: it does not)
    std::vector<std::wstring> extensions; // Extensions: without the dot, joined by '|'; any one, letter case aside
    int kind = 0;                    // Kind: 0 files and folders (absent), 1 files only (file), 2 folders only (folder)
    DWORD color = 0;
    DWORD text = 0; // TextColor; 0 keeps the theme's text colour
    // DarkColor, DarkTextColor: color and text while apps use the dark theme (darkColor 0: color and text there too)
    DWORD darkColor = 0, darkText = 0;
    // Gradient horizontal or vertical: color to EndColor, darkColor to DarkEndColor (end 0: one colour; darkEnd 0: one
    // colour in the dark theme)
    DWORD end = 0, darkEnd = 0; bool vertical = false;
    int withinDays = 0, beforeDays = 0;  // ModifiedWithinDays / ModifiedBeforeDays: modified in the last N days, or earlier; both: between
    int fromDay = 0, untilDay = 0;       // ModifiedFrom / ModifiedUntil as yyyymmdd: modified on or after, on or before that local day
    ULONGLONG minSize = 0, maxSize = 0;  // MinSize / MaxSize in bytes; both: from MinSize to MaxSize
    std::wstring folder;    // Folder without a trailing backslash ("D:" for D:\); empty: every folder
    bool subfolders = true; // Subfolders: 1 the folder and every folder inside it, 0 that folder only
    std::vector<std::pair<std::wstring,bool>> more; // Folder2, Subfolders2, ...: the rule's other folders, as it is read
    // ExcludeFolder1, ExcludeSubfolders1, ...: folders the rule does not meet an item in (the rules after it still may)
    std::vector<std::pair<std::wstring,bool>> excluded;
    bool none = false;      // a folder of [Exclude]: meets every item in it and paints nothing (see readRules)
    std::wstring name;      // Name, for the File Explorer menu
    int section = 0;        // N of [RuleN]; 0 the new-rule window's rule (preview.ini)
    bool needsItem() const {return withinDays || beforeDays || fromDay || untilDay || minSize || maxSize;}
    // what only the item can tell: file or folder, the extension, and the name with an extension the row may hide
    bool needsFacts() const {return kind || !extensions.empty() || (!words.empty() && withExtension);}
    bool usable() const {return none || (color && (!words.empty() || needsItem() || !folder.empty() || kind || !extensions.empty()));}
};
static DWORD hexColour(const wchar_t* value){ // "#RRGGBB" as DirectUI's colour (alpha in the top byte, then B, G, R), or 0
    if(!value || value[0]!=L'#' || wcslen(value)!=7 || wcsspn(value+1,L"0123456789abcdefABCDEF")!=6)return 0;
    unsigned long rgb=wcstoul(value+1,nullptr,16);
    return 0xff000000u | RGB(rgb>>16,(rgb>>8)&255,rgb&255);
}
// A painted row's colour as its state shows it: under the mouse (step 1) or selected (step 2) the same colour 5 or 10
// lower in CIELAB lightness with a* and b* kept, each channel then held in 0..255; a colour darker than 25 is made lighter
// instead, where darker would not show. The settings app's preview works it out the same way (ColorMath.Shade).
static DWORD shaded(DWORD colour,int step){
    if(step<=0)return colour;
    auto lin=[](int v){double x=v/255.0;return x<=0.04045?x/12.92:pow((x+0.055)/1.055,2.4);};
    const double r=lin(colour&255),g=lin((colour>>8)&255),b=lin((colour>>16)&255),e=216.0/24389,k=24389.0/27;
    auto f=[&](double t){return t>e?pow(t,1.0/3):(k*t+16)/116;};
    double fx=f((0.4124*r+0.3576*g+0.1805*b)/0.95047),fy=f(0.2126*r+0.7152*g+0.0722*b),fz=f((0.0193*r+0.1192*g+0.9505*b)/1.08883);
    double L=116*fy-16;const double A=500*(fx-fy),B=200*(fy-fz);
    L=L<25?L+5*step:L-5*step;
    fy=(L+16)/116;fx=fy+A/500;fz=fy-B/200;
    auto inv=[&](double t){return t*t*t>e?t*t*t:(116*t-16)/k;};
    const double x=inv(fx)*0.95047,y=inv(fy),z=inv(fz)*1.08883;
    auto gam=[](double v){v=(std::max)(0.0,(std::min)(1.0,v));return (int)floor((v<=0.0031308?12.92*v:1.055*pow(v,1/2.4)-0.055)*255+0.5);};
    return 0xff000000u | RGB(gam(3.2406*x-1.5372*y-0.4986*z),gam(-0.9689*x+1.8758*y+0.0415*z),gam(0.0557*x-0.2040*y+1.0570*z));
}
// The rules in order, enabled and usable ones only: a row takes the first rule it meets.
static thread_local std::vector<GlobalRule> rules;
static bool needsItems(){for(auto& r:rules)if(r.needsItem())return true;return false;}
static bool anyFolder(){for(auto& r:rules)if(!r.folder.empty() || !r.excluded.empty())return true;return false;} // the view's folder counts
static bool anyNames(){for(auto& r:rules)if(!r.words.empty() || r.needsFacts())return true;return false;}
static bool anyText(){for(auto& r:rules)if(r.text || r.darkText)return true;return false;}
// A full path, "D:\..." or "\\server\share\...", without a trailing backslash: no empty, "." or ".." part, and none of
// the characters Windows does not allow in a path.
static bool fullPath(const std::wstring& path){
    size_t at;
    if(path.size()>=2 && (path[0]|32)>=L'a' && (path[0]|32)<=L'z' && path[1]==L':')at=2;
    else if(path.size()>2 && path[0]==L'\\' && path[1]==L'\\'){
        size_t server=path.find(L'\\',2);
        if(server==std::wstring::npos || server+1>=path.size())return false; // a server without a share
        at=1;
    }else return false;
    if(at==2 && path.size()>2 && path[2]!=L'\\')return false; // "D:folder" is relative to the drive's current folder
    for(size_t start=at+1;start<=path.size();){
        size_t end=path.find(L'\\',start);if(end==std::wstring::npos)end=path.size();
        std::wstring part=path.substr(start,end-start);
        if(part.empty() || part==L"." || part==L".." || part.find_first_of(L"<>:\"/|?*")!=std::wstring::npos)return false;
        for(wchar_t c:part)if(c<32)return false;
        start=end+1;
    }
    return true;
}
// Keys and section names compare without letter case, as GetPrivateProfileString reads them.
static bool sameText(const std::wstring& a,const std::wstring& b){
    return CompareStringOrdinal(a.c_str(),static_cast<int>(a.size()),b.c_str(),static_cast<int>(b.size()),TRUE)==CSTR_EQUAL;
}
struct NoCase {bool operator()(const std::wstring& a,const std::wstring& b)const{
    return CompareStringOrdinal(a.c_str(),static_cast<int>(a.size()),b.c_str(),static_cast<int>(b.size()),TRUE)==CSTR_LESS_THAN;}};
// rules.ini or preview.ini read once and taken apart as GetPrivateProfileString and GetPrivateProfileSection read it,
// instead of the whole file read again for each key: UTF-16 (without its byte order mark) when IsTextUnicode with every
// test takes it for that, as they decide, else the ANSI code page (a UTF-8 mark is then text in the first line). Lines
// end at CR or LF. A line that starts with '[' starts a section, named up to ']'; only the first section of a name
// counts, and in it the first "key=value" line of a key. Lines, names, keys and values without the characters up to the
// space around them (tabs, control characters, NUL), a value without one pair of like quotes around it. failed: the file
// is there but was not read (another program has it open sharing nothing, no access, 64 MB or more, a read error).
// A file's handle, closed on every way out (an allocation while it is open can throw).
struct FileHandle {
    HANDLE h;
    ~FileHandle(){if(h!=INVALID_HANDLE_VALUE)CloseHandle(h);}
};
struct Profile {
    std::map<std::wstring,std::vector<std::wstring>,NoCase> sections;
    bool failed=false;
    static std::wstring trim(const std::wstring& t){
        size_t a=0,b=t.size();
        while(a<b && t[a]<=L' ')++a;
        while(b>a && t[b-1]<=L' ')--b;
        return t.substr(a,b-a);
    }
    explicit Profile(const std::wstring& path){
        std::string bytes;
        {
            const FileHandle file{CreateFileW(path.c_str(),GENERIC_READ,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,nullptr,OPEN_EXISTING,0,nullptr)};
            if(file.h==INVALID_HANDLE_VALUE){const DWORD e=GetLastError();failed=e!=ERROR_FILE_NOT_FOUND && e!=ERROR_PATH_NOT_FOUND;return;}
            LARGE_INTEGER size{};
            if(!GetFileSizeEx(file.h,&size) || size.QuadPart>=(64<<20)){failed=true;return;}
            bytes.resize(static_cast<size_t>(size.QuadPart));
            DWORD got=0;
            if(!bytes.empty() && !(ReadFile(file.h,&bytes[0],static_cast<DWORD>(bytes.size()),&got,nullptr) && got==bytes.size())){failed=true;return;}
        }
        std::wstring text;
        INT tests=-1;
        if(IsTextUnicode(bytes.data(),static_cast<int>(bytes.size()),&tests)){
            text.assign(reinterpret_cast<const wchar_t*>(bytes.data()),bytes.size()/2);
            if(!text.empty() && text[0]==0xFEFF)text.erase(0,1);
        }else{
            int n=MultiByteToWideChar(CP_ACP,0,bytes.data(),static_cast<int>(bytes.size()),nullptr,0);
            text.resize(n>0?n:0);
            if(n>0)MultiByteToWideChar(CP_ACP,0,bytes.data(),static_cast<int>(bytes.size()),&text[0],n);
        }
        std::vector<std::wstring>* at=nullptr;
        for(size_t start=0;start<text.size();){
            size_t end=text.find_first_of(L"\r\n",start);if(end==std::wstring::npos)end=text.size();
            const std::wstring line=trim(text.substr(start,end-start));
            start=end+1;
            if(line.empty())continue;
            if(line[0]==L'['){
                auto made=sections.emplace(trim(line.substr(1,line.find(L']')-1)),std::vector<std::wstring>());
                at=made.second?&made.first->second:nullptr;
            }
            else if(at)at->push_back(line);
        }
    }
    // as GetPrivateProfileSectionW(section,...)!=0: the section has a line that is not a comment (';')
    bool listed(const wchar_t* section)const{
        auto s=sections.find(section);
        if(s!=sections.end())for(auto& line:s->second)if(line[0]!=L';')return true;
        return false;
    }
    // as GetPrivateProfileStringW(section,key,L"",out,size,file): the value cut to size-1 characters, and its length (0
    // when the key is absent)
    DWORD get(const wchar_t* section,const wchar_t* key,wchar_t* out,DWORD size)const{
        std::wstring value;
        auto s=sections.find(section);
        if(s!=sections.end())for(auto& line:s->second){
            size_t eq=line.find(L'=');
            if(eq==std::wstring::npos || !sameText(trim(line.substr(0,eq)),key))continue;
            value=trim(line.substr(eq+1));
            if(value.size()>=2 && (value[0]==L'"' || value[0]==L'\'') && value.back()==value[0])value=value.substr(1,value.size()-2);
            break;
        }
        const DWORD n=static_cast<DWORD>((std::min)(value.size(),static_cast<size_t>(size-1)));
        value.copy(out,n);out[n]=0;
        return n;
    }
};
// A whole-number key: 0 when absent or empty, the value when it is digits within [1,max], -1 otherwise.
static long long wholeKey(const wchar_t* section,const wchar_t* key,long long max,const Profile& file){
    wchar_t text[24]{};
    DWORD n=file.get(section,key,text,24);
    if(!n)return 0;
    if(n>16 || wcsspn(text,L"0123456789")!=n)return -1; // the settings app's 999999 GB has 16 digits
    long long value=_wtoi64(text);
    return value>=1 && value<=max?value:-1;
}
// A day key (ModifiedFrom, ModifiedUntil): yyyy-MM-dd, a real day from the year 1601 on, as yyyymmdd in day (0 when
// absent or empty). false when it is present and not such a day.
static bool dayKey(const wchar_t* section,const wchar_t* key,const Profile& file,int& day){
    wchar_t text[12]{};day=0;
    const DWORD n=file.get(section,key,text,12);
    if(!n)return true;
    if(n!=10 || text[4]!=L'-' || text[7]!=L'-')return false;
    for(int i:{0,1,2,3,5,6,8,9})if(text[i]<L'0' || text[i]>L'9')return false;
    SYSTEMTIME s{};FILETIME t;
    s.wYear=static_cast<WORD>(_wtoi(text));s.wMonth=static_cast<WORD>(_wtoi(text+5));s.wDay=static_cast<WORD>(_wtoi(text+8));
    if(!SystemTimeToFileTime(&s,&t))return false; // no such day, or before 1601
    day=s.wYear*10000+s.wMonth*100+s.wDay;
    return true;
}
// A key of a few values: fallback when absent or empty, the index of its value among values, -1 for anything else.
static int choiceKey(const wchar_t* section,const wchar_t* key,std::initializer_list<const wchar_t*> values,int fallback,const Profile& file){
    wchar_t text[16]{};
    if(!file.get(section,key,text,16))return fallback;
    int i=0;
    for(const wchar_t* value:values){if(!wcscmp(text,value))return i;++i;}
    return -1;
}
// "a|b|c" as its parts, empty ones left out
static std::vector<std::wstring> parts(const std::wstring& text){
    std::vector<std::wstring> out;
    for(size_t start=0;start<=text.size();){
        size_t end=text.find(L'|',start);if(end==std::wstring::npos)end=text.size();
        if(end>start)out.push_back(text.substr(start,end-start));
        start=end+1;
    }
    return out;
}
// A folder and whether the folders inside it count, from the keys Folder<number> and Subfolders<number> (number empty:
// Folder, Subfolders; prefix "Exclude": ExcludeFolder<number>, ExcludeSubfolders<number>). Folder: a full path of at
// most 1024 characters; one trailing backslash ("D:\") is dropped. Subfolders: absent or 1 includes the folders inside
// it, 0 does not. 1 read, 0 no such folder, -1 malformed.
static int readFolder(const wchar_t* section,const std::wstring& number,const Profile& file,std::wstring& folder,bool& subfolders,const wchar_t* prefix=L""){
    std::vector<wchar_t> text(1026);
    DWORD length=file.get(section,(prefix+(L"Folder"+number)).c_str(),text.data(),1026);
    if(!length)return 0;
    if(length>1024 || (length==2 && text[1]==L':'))return -1; // "D:" is the drive's current folder; its root is "D:\"
    folder.assign(text.data(),length);
    if(folder.back()==L'\\')folder.pop_back();
    if(!fullPath(folder))return -1;
    wchar_t sub[4]{};
    DWORD subLength=file.get(section,(prefix+(L"Subfolders"+number)).c_str(),sub,4);
    if(subLength && (subLength!=1 || (sub[0]!=L'0' && sub[0]!=L'1')))return -1;
    subfolders=!subLength || sub[0]==L'1';
    return 1;
}
const int maxFolders=20,maxExcluded=50; // the folders of one rule, and those of [Exclude], as the settings app allows
static GlobalRule readRule(const wchar_t* section,const Profile& file){
    wchar_t keyword[258]{}, color[10]{}, text[10]{}, enabled[4]{};
    // Enabled: absent or 1 on, 0 off; anything else is malformed, so off
    DWORD on=file.get(section,L"Enabled",enabled,4);
    if(on && wcscmp(enabled,L"1"))return {};
    DWORD length = file.get(section,L"Keyword",keyword,258);
    if(length>255)return {};
    if(file.get(section,L"Color",color,10)!=7)return {};
    GlobalRule result;
    result.keyword=keyword;
    result.words=parts(result.keyword);
    result.color=hexColour(color);
    if(!result.color)return {};
    // an absent or malformed TextColor leaves the theme's text colour
    if(file.get(section,L"TextColor",text,10)==7)result.text=hexColour(text);
    // DarkColor as Color: malformed turns the rule off. DarkTextColor counts only with it, and as TextColor
    wchar_t dark[10]{},darkText[10]{};
    if(DWORD n=file.get(section,L"DarkColor",dark,10)){
        if(n!=7 || !(result.darkColor=hexColour(dark)))return {};
        if(file.get(section,L"DarkTextColor",darkText,10)==7)result.darkText=hexColour(darkText);
    }
    // Gradient horizontal or vertical (absent: one colour) with EndColor as Color, and DarkEndColor (with DarkColor) as
    // DarkColor: malformed turns the rule off. Without Gradient they do not count (the settings app keeps them for a
    // gradient switched on again)
    const int gradient=choiceKey(section,L"Gradient",{L"horizontal",L"vertical"},-2,file);
    if(gradient==-1)return {};
    if(gradient>=0){
        wchar_t end[10]{},darkEnd[10]{};
        file.get(section,L"EndColor",end,10);
        if(!(result.end=hexColour(end)))return {};
        if(result.darkColor && file.get(section,L"DarkEndColor",darkEnd,10) && !(result.darkEnd=hexColour(darkEnd)))return {};
        result.vertical=gradient==1;
    }
    // Match start or exact (absent: contains), Kind file or folder (absent: both), WithExtension 0 or 1, MatchCase 0 or 1
    // (absent: 0), Extensions at most 255 characters. A rule from before WithExtension has none: it compares the
    // extension too when a name has a dot (".pdf"), as such a rule matched the names shown with their extension.
    bool dotted=std::any_of(result.words.begin(),result.words.end(),[](const std::wstring& w){return w.find(L'.')!=std::wstring::npos;});
    int match=choiceKey(section,L"Match",{L"contains",L"start",L"exact"},0,file),kind=choiceKey(section,L"Kind",{L"any",L"file",L"folder"},0,file);
    int whole=choiceKey(section,L"WithExtension",{L"0",L"1"},dotted,file),cased=choiceKey(section,L"MatchCase",{L"0",L"1"},0,file);
    wchar_t extensions[258]{};
    if(match<0 || kind<0 || whole<0 || cased<0 || file.get(section,L"Extensions",extensions,258)>255)return {};
    result.match=match;result.kind=kind;result.withExtension=whole==1;result.matchCase=cased==1;
    // extensions without their leading dots (".PDF" is pdf); a list of names or extensions with nothing in it ("|") is
    // malformed
    for(auto& e:parts(extensions)){e.erase(0,e.find_first_not_of(L'.'));if(!e.empty())result.extensions.push_back(e);}
    if((!result.keyword.empty() && result.words.empty()) || (extensions[0] && result.extensions.empty()))return {};
    // A condition that is present but malformed turns the whole rule off: ignoring it would paint more rows than asked.
    // Both keys of one kind make a range: modified more than before and less than within days ago (before < within),
    // a size from MinSize to MaxSize (MinSize <= MaxSize). A range that holds nothing is malformed too.
    long long within=wholeKey(section,L"ModifiedWithinDays",36500,file),before=wholeKey(section,L"ModifiedBeforeDays",36500,file);
    long long least=wholeKey(section,L"MinSize",1LL<<50,file),most=wholeKey(section,L"MaxSize",1LL<<50,file);
    if(within<0 || before<0 || least<0 || most<0 || (within && before && before>=within) || (least && most && least>most))return {};
    result.withinDays=static_cast<int>(within);result.beforeDays=static_cast<int>(before);
    // days of the month: from not after until, and not with a number of days (the settings app writes one or the other)
    int from=0,until=0;
    if(!dayKey(section,L"ModifiedFrom",file,from) || !dayKey(section,L"ModifiedUntil",file,until) || (from && until && from>until) ||
       ((from || until) && (within || before)))return {};
    result.fromDay=from;result.untilDay=until;
    result.minSize=static_cast<ULONGLONG>(least);result.maxSize=static_cast<ULONGLONG>(most);
    // Folder and Subfolders (readFolder); with a folder, the rule's other folders too: Folder2 and Subfolders2, and so
    // on up to maxFolders, read until the first number without a folder. A malformed one turns the whole rule off.
    const int first=readFolder(section,L"",file,result.folder,result.subfolders);
    if(first<0)return {};
    for(int i=2;first && i<=maxFolders;++i){
        std::wstring folder;bool sub=true;
        const int read=readFolder(section,std::to_wstring(i),file,folder,sub);
        if(read<0)return {};
        if(!read)break;
        result.more.emplace_back(folder,sub);
    }
    // the folders the rule does not paint in, with or without folders of its own: ExcludeFolder1 and ExcludeSubfolders1,
    // and so on as its folders are read. A malformed one turns the whole rule off: leaving it out would paint there.
    for(int i=1;i<=maxFolders;++i){
        std::wstring folder;bool sub=true;
        const int read=readFolder(section,std::to_wstring(i),file,folder,sub,L"Exclude");
        if(read<0)return {};
        if(!read)break;
        result.excluded.emplace_back(folder,sub);
    }
    wchar_t name[66]{};
    file.get(section,L"Name",name,66);
    result.name=name;
    return result.usable()?result:GlobalRule{};
}
// %LOCALAPPDATA%\FileTint\<file>, or empty
static std::wstring dataPath(const wchar_t* file){
    PWSTR local=nullptr;
    if(FAILED(SHGetKnownFolderPath(FOLDERID_LocalAppData,0,nullptr,&local)))return L"";
    std::wstring path;
    try{path=std::wstring(local)+L"\\FileTint\\"+file;}catch(...){CoTaskMemFree(local);throw;}
    CoTaskMemFree(local);
    return path;
}
// How many rules and items painted directly there can be, as the settings app's "Change limits" sets them:
// HKEY_CURRENT_USER\Software\FileTint MaxRules (1 to 1000) and MaxItems (1 to 5000); none or another value is 100 and
// 500. Read each time rules.ini is, so a change counts from the next reading.
static int limitOf(const wchar_t* name,DWORD fallback,DWORD top){
    DWORD value=0,size=sizeof value;
    if(RegGetValueW(HKEY_CURRENT_USER,L"Software\\FileTint",name,RRF_RT_REG_DWORD,nullptr,&value,&size)!=ERROR_SUCCESS || value<1 || value>top)value=fallback;
    return static_cast<int>(value);
}
static int maxRules(){return limitOf(L"MaxRules",100,1000);}
static int maxItems(){return limitOf(L"MaxItems",500,5000);}
// rules.ini holds [Rule1], [Rule2], ... in order, up to maxRules, read until the first missing number. A file from before
// there were several rules has only [Global]: it is read as the one rule. A malformed or switched-off rule is left out
// and the rules after it still count. preview: also the rule the new-rule window shows while it is open (preview.ini),
// after the others, so the sort below puts it last among its folder's rules, where adding it puts it.
// A rule of several folders is here once for each folder, each time with that folder alone: so the rule counts in each
// folder by the folder it has there. [Exclude] holds the folders rules for every folder do not paint in: Folder1 and
// Subfolders1, and so on up to maxExcluded, read until the first number without a folder (a malformed one is left
// out). Each is here as a rule of that folder that meets every item and paints nothing (none), after the rules of
// folders and before those for every folder: in it a folder's rule still paints, and no rule for every folder is
// reached.
// rules.ini or preview.ini there but not read (Profile's failed), their folder not known, or not enough memory for them
// (1000 rules of 20 folders are 20000 here): no rules, *failed is set (the window's callers then keep the rules they have
// and read again), and File Explorer's callbacks, which call this, see no exception.
static std::vector<GlobalRule> readRules(bool preview=true,bool* failed=nullptr) try{
    std::wstring path=dataPath(L"rules.ini");
    if(path.empty()){if(failed)*failed=true;return {};} // where the file is not known: not read, not absent
    const Profile file(path);
    if(file.failed){if(failed)*failed=true;return {};}
    std::vector<GlobalRule> result;
    auto add=[&](GlobalRule r){
        if(!r.usable())return;
        std::vector<std::pair<std::wstring,bool>> more;more.swap(r.more);
        result.push_back(r);
        for(auto& other:more){r.folder=other.first;r.subfolders=other.second;result.push_back(r);}
    };
    if(!file.listed(L"Rule1")){
        GlobalRule old=readRule(L"Global",file);
        old.section=1; // the settings app shows it as the first rule
        add(old);
    }
    else for(int i=1,most=maxRules();i<=most;++i){
        wchar_t section[16];swprintf_s(section,L"Rule%d",i);
        if(!file.listed(section))break;
        GlobalRule r=readRule(section,file);
        r.section=i;
        add(r);
    }
    if(preview){
        const std::wstring at=dataPath(L"preview.ini");
        if(at.empty()){if(failed)*failed=true;return {};}
        const Profile shown(at);
        if(shown.failed){if(failed)*failed=true;return {};}
        add(readRule(L"Rule1",shown));
    }
    // without a rule for every folder there is nothing for them to stop
    const bool every=std::any_of(result.begin(),result.end(),[](const GlobalRule& r){return r.folder.empty();});
    for(int i=1;every && i<=maxExcluded;++i){
        GlobalRule out;out.none=true;
        const int read=readFolder(L"Exclude",std::to_wstring(i),file,out.folder,out.subfolders);
        if(!read)break;
        if(read>0)result.push_back(out);
    }
    // Rules of an inner folder before those of the folders around it, then the excluded folders, rules for every folder
    // last; rules of one folder keep their order. The folders of the rules one item can meet each hold the next, so the
    // longer path is the inner one.
    auto rank=[](const GlobalRule& r){return r.none?1:r.folder.empty()?2:0;};
    std::stable_sort(result.begin(),result.end(),[&](const GlobalRule& a,const GlobalRule& b){
        return rank(a)!=rank(b)?rank(a)<rank(b):!a.none && a.folder.size()>b.folder.size();});
    return result;
}catch(...){if(failed)*failed=true;return {};}
static HWND activeList();
static thread_local HWND frame;
static LONG locks;
static thread_local ULONGLONG expires;
static thread_local uintptr_t lastStyled;
// Diagnostics. Nothing is written unless HKEY_CURRENT_USER\Software\FileTint has LogFolder, a string naming an
// existing folder; then command.log (what happened) and timeline.csv (when) go there. Each Explorer process reads it
// once. The automatic tests set it to their results folder.
static const std::wstring& logFolder(){
    static const std::wstring folder=[]{
        wchar_t path[MAX_PATH]{};DWORD size=sizeof path;
        if(SHRegGetValueW(HKEY_CURRENT_USER,L"Software\\FileTint",L"LogFolder",SRRF_RT_REG_SZ,nullptr,path,&size)!=ERROR_SUCCESS)path[0]=0;
        return std::wstring(path);
    }();
    return folder;
}
// not enough memory for the path: nothing is written, and the callers (File Explorer's callbacks among them) see no
// exception
static FILE* openLog(const wchar_t* name) try{
    if(logFolder().empty())return nullptr;
    FILE* f=nullptr;
    return _wfopen_s(&f,(logFolder()+L"\\"+name).c_str(),L"a")?nullptr:f;
}catch(...){return nullptr;}
static void trace(const char* kind, HWND list, long detail=0){
    LARGE_INTEGER time; QueryPerformanceCounter(&time);
    static FILE* out=openLog(L"timeline.csv");
    if(out){fprintf(out,"%lld,%s,%lld,%ld\n",time.QuadPart,kind,(long long)(LONG_PTR)list,detail);fflush(out);}
}

static void logtext(const char* format,...){
    FILE* f=openLog(L"command.log");
    if(!f)return;
    va_list args;va_start(args,format);vfprintf(f,format,args);va_end(args);
    fputc('\n',f);fclose(f);
}
static void logline(const char* msg, long long v=0){logtext("%s: %lld",msg,v);}
static std::string utf8(const wchar_t* text){
    int n=text?WideCharToMultiByte(CP_UTF8,0,text,-1,nullptr,0,nullptr,nullptr):0;
    std::string out(n>1?n-1:0,'\0');
    if(n>1)WideCharToMultiByte(CP_UTF8,0,text,-1,&out[0],n,nullptr,nullptr);
    return out;
}
static void logRule(const char* what){
    if(logFolder().empty())return; // no log: the lines are not made either
    logtext("%s: %zu usable rule(s)",what,rules.size());
    for(size_t i=0;i<rules.size();++i){
        const GlobalRule& rule=rules[i];
        std::wstring extensions;for(auto& e:rule.extensions)extensions+=(extensions.empty()?L"":L"|")+e;
        std::wstring skipped; // ", not in "D:\a" and its subfolders, "D:\b" only"
        for(auto& s:rule.excluded)skipped+=(skipped.empty()?L", not in \"":L", \"")+s.first+(s.second?L"\" and its subfolders":L"\" only");
        logtext("%s %zu: keyword \"%s\" (%zu name(s), %s, %s%s), kind %s, extensions \"%s\", modified within %d / before %d days, size min %llu / max %llu, colour %08lx, text colour %08lx (0 = theme), folder \"%s\"%s%s, dark colour %08lx, dark text colour %08lx, modified from %d until %d, gradient end %08lx / dark %08lx%s",
                what,i+1,utf8(rule.keyword.c_str()).c_str(),rule.words.size(),rule.match==0?"contains":rule.match==1?"starts with":"is",
                rule.withExtension?"with the extension":"without the extension",rule.matchCase?", match case":"",rule.kind==0?"any":rule.kind==1?"files":"folders",
                utf8(extensions.c_str()).c_str(),rule.withinDays,rule.beforeDays,rule.minSize,rule.maxSize,rule.color,rule.text,
                utf8(rule.folder.c_str()).c_str(),rule.none?(rule.subfolders?" and its subfolders, excluded: paints nothing":" only, excluded: paints nothing"):
                rule.folder.empty()?" (every folder)":rule.subfolders?" and its subfolders":" only",utf8(skipped.c_str()).c_str(),rule.darkColor,rule.darkText,rule.fromDay,rule.untilDay,
                rule.end,rule.darkEnd,!rule.end?"":rule.vertical?" top to bottom":" left to right");
    }
}

// Safety. Every read of Explorer's private memory goes through readAt: an access violation there turns this helper
// off for the rest of the process. A self-check that disagrees hooks nothing for that file list (skip) and the next
// list, or the same list window showing another view (skippedView), is checked again. Whether to paint never depends
// on file versions; they are only logged.
static volatile LONG disabled;
static thread_local HWND skippedList;
static thread_local ComPtr<IShellView> skippedView; // the view the refused list showed then
static ComPtr<IShellView> viewOf(HWND list);
static bool readRaw(const void* address,void* out,size_t size){
    __try{memcpy(out,address,size);return true;}
    __except(GetExceptionCode()==EXCEPTION_ACCESS_VIOLATION?EXCEPTION_EXECUTE_HANDLER:EXCEPTION_CONTINUE_SEARCH){return false;}
}
template<class T> static bool readAt(const void* base,size_t offset,T* out,const char* where){
    if(readRaw(static_cast<const char*>(base)+offset,out,sizeof(T)))return true;
    if(!InterlockedExchange(&disabled,1))logtext("disabled: access violation at %s",where);
    return false;
}
static void skip(HWND list,const char* format,...){
    char text[640];
    va_list args;va_start(args,format);vsprintf_s(text,format,args);va_end(args);
    skippedList=list;skippedView=viewOf(list);logtext("skipped: %s",text);
}
static std::string fileVersion(const wchar_t* module){
    wchar_t path[MAX_PATH]{};
    HMODULE loaded=GetModuleHandleW(module);
    if(!loaded || !GetModuleFileNameW(loaded,path,MAX_PATH)){
        GetSystemDirectoryW(path,MAX_PATH);wcscat_s(path,L"\\");wcscat_s(path,module);
    }
    DWORD size=GetFileVersionInfoSizeW(path,nullptr);
    std::vector<BYTE> data(size);
    VS_FIXEDFILEINFO* info=nullptr;UINT length=0;
    if(!size || !GetFileVersionInfoW(path,0,size,data.data()) ||
       !VerQueryValueW(data.data(),L"\\",reinterpret_cast<void**>(&info),&length) || !info)return "unknown";
    char text[48];
    sprintf_s(text,"%u.%u.%u.%u",HIWORD(info->dwFileVersionMS),LOWORD(info->dwFileVersionMS),
              HIWORD(info->dwFileVersionLS),LOWORD(info->dwFileVersionLS));
    return text;
}
static void logVersions(){
    static LONG once;
    if(InterlockedExchange(&once,1))return;
    logtext("versions: dui70.dll %s, ExplorerFrame.dll %s",fileVersion(L"dui70.dll").c_str(),fileVersion(L"ExplorerFrame.dll").c_str());
    logtext("build: names from GetAccName, new list host from its window data, text colour from TextColor, date and size from the folder view's items, folder rules, items painted directly, File Explorer menu, state borders and shades on painted rows%s",GUARD_NOTE);
}

static thread_local std::set<void*> watched;
// end: a gradient's second colour (0 one colour), left to right or (vertical) top to bottom
struct Paint {DWORD color=0,text=0,end=0;bool vertical=false;
              bool operator==(const Paint& o)const{return color==o.color && text==o.text && end==o.end && vertical==o.vertical;}};
static thread_local std::map<void*,Paint> colored;    // painted rows and the colours of the rule they were painted for
static thread_local std::map<void*,int> shadeShown;   // painted rows: the state step their colour was last set for (shaded)
static thread_local std::map<void*,DWORD> textColored; // rows this helper gave a text colour, and that colour
// A painted row's state border (showState): its width (-1 after a change that failed, so the next state change tries
// again), and for its padding and margin the value the row had before, whether File Explorer had set that value itself
// (local) or the style gave it, and whether this helper has changed it.
struct Box {RECT was;bool local,changed;};
struct Ring {int width;Box padding,margin;};
static thread_local std::map<void*,Ring> ringed;

// rules.ini as lines, for the items painted directly and the File Explorer menu's changes: the lines before the first
// section, then each section with its lines, all kept as written. Taken apart as Profile (and the settings app's) reads
// it: lines end at CR, LF or both; a line that starts with '[' starts a section, named up to ']'; lines, names, keys and
// values without the characters up to the space around them; keys and section names compare without letter case; the
// first of two alike counts; a value without one pair of like quotes around it.
struct IniFile {
    struct Section {std::wstring name;std::vector<std::wstring> lines;};
    std::vector<std::wstring> head;
    std::vector<Section> sections;
    static std::wstring trim(const std::wstring& t){return Profile::trim(t);}
    static bool keyOf(const std::wstring& line,std::wstring& key,std::wstring& value){
        size_t eq=line.find(L'=');
        if(eq==std::wstring::npos)return false;
        key=trim(line.substr(0,eq));value=trim(line.substr(eq+1));
        return !key.empty();
    }
    Section* find(const std::wstring& name){for(auto& s:sections)if(sameText(s.name,name))return &s;return nullptr;}
    // the first section of each name (as find takes it), to look many up at once; good until the sections change
    typedef std::map<std::wstring,Section*,NoCase> Index;
    Index index(){Index named;for(auto& s:sections)named.emplace(s.name,&s);return named;}
    // a section that is there with a line that is not a comment (';'), as Profile::listed finds one
    static Section* present(const Index& named,const std::wstring& name){
        auto s=named.find(name);
        if(s!=named.end())for(auto& l:s->second->lines){const std::wstring t=trim(l);if(!t.empty() && t[0]!=L';')return s->second;}
        return nullptr;
    }
    static std::wstring get(const Section& s,const wchar_t* key){
        for(auto& l:s.lines){
            std::wstring k,v;
            if(!keyOf(l,k,v) || !sameText(k,key))continue;
            if(v.size()>=2 && (v[0]==L'"' || v[0]==L'\'') && v.back()==v[0])v=v.substr(1,v.size()-2);
            return v;
        }
        return L"";
    }
    // replaces the key's line, or adds one after the section's last key; an empty value takes the key out, every line
    // of it (get reads the first: a second one left would take its place)
    static void set(Section& s,const wchar_t* key,const std::wstring& value){
        for(size_t i=0;i<s.lines.size();++i){
            std::wstring k,v;
            if(!keyOf(s.lines[i],k,v) || !sameText(k,key))continue;
            if(value.empty()){s.lines.erase(s.lines.begin()+i);--i;continue;}
            s.lines[i]=std::wstring(key)+L"="+value;
            return;
        }
        if(value.empty())return;
        size_t at=s.lines.size();
        while(at>0 && trim(s.lines[at-1]).empty())--at;
        s.lines.insert(s.lines.begin()+at,std::wstring(key)+L"="+value);
    }
    Section& add(const std::wstring& name){
        sections.push_back({name,{}});
        return sections.back();
    }
};
// Reads the file: UTF-16 with its byte order mark (as the settings app writes it), UTF-8 with one (which Profile takes in
// the ANSI code page), or else as Profile does, UTF-16 when IsTextUnicode takes it for that and the ANSI code page
// otherwise. *absent: there is no file (not an error). At most 64 MB,
// as Profile reads: 5000 items and 1000 rules with every value as long as it can be come to less than 16 MB.
static bool loadIni(const std::wstring& path,IniFile& f,bool* absent=nullptr){
    f=IniFile();
    if(absent)*absent=false;
    std::string bytes;
    {
        const FileHandle file{CreateFileW(path.c_str(),GENERIC_READ,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,nullptr,OPEN_EXISTING,0,nullptr)};
        if(file.h==INVALID_HANDLE_VALUE){
            DWORD e=GetLastError();
            bool none=e==ERROR_FILE_NOT_FOUND || e==ERROR_PATH_NOT_FOUND;
            if(absent)*absent=none;
            return none;
        }
        LARGE_INTEGER size{};
        if(!GetFileSizeEx(file.h,&size) || size.QuadPart>=(64<<20))return false;
        bytes.resize(static_cast<size_t>(size.QuadPart));
        DWORD got=0;
        if(!bytes.empty() && !(ReadFile(file.h,&bytes[0],static_cast<DWORD>(bytes.size()),&got,nullptr) && got==bytes.size()))return false;
    }
    std::wstring text;
    const bool utf8=bytes.size()>=3 && !memcmp(bytes.data(),"\xEF\xBB\xBF",3);
    INT tests=-1;
    if(bytes.size()>=2 && static_cast<BYTE>(bytes[0])==0xFF && static_cast<BYTE>(bytes[1])==0xFE)
        text.assign(reinterpret_cast<const wchar_t*>(bytes.data()+2),(bytes.size()-2)/2);
    else if(!utf8 && IsTextUnicode(bytes.data(),static_cast<int>(bytes.size()),&tests))
        text.assign(reinterpret_cast<const wchar_t*>(bytes.data()),bytes.size()/2);
    else{
        const UINT page=utf8?CP_UTF8:CP_ACP;const size_t skip=utf8?3:0;
        int n=MultiByteToWideChar(page,0,bytes.data()+skip,static_cast<int>(bytes.size()-skip),nullptr,0);
        text.resize(n>0?n:0);
        if(n>0)MultiByteToWideChar(page,0,bytes.data()+skip,static_cast<int>(bytes.size()-skip),&text[0],n);
    }
    IniFile::Section* at=nullptr;
    for(size_t start=0;start<text.size();){
        size_t end=text.find_first_of(L"\r\n",start);if(end==std::wstring::npos)end=text.size();
        std::wstring line=text.substr(start,end-start);
        start=end+(end+1<text.size() && text[end]==L'\r' && text[end+1]==L'\n'?2:1);
        std::wstring t=IniFile::trim(line);
        if(!t.empty() && t[0]==L'['){at=&f.add(IniFile::trim(t.substr(1,t.find(L']')-1)));continue;}
        (at?at->lines:f.head).push_back(line);
    }
    return true;
}
// Writes the whole file (UTF-16 with its mark) to a new file beside it, then puts that in its place; a file another
// writer is replacing just then is tried again, up to 5 times over half a second.
static bool saveIni(const std::wstring& path,const IniFile& f){
    std::wstring text=L"\xFEFF";
    for(auto& l:f.head)text+=l+L"\r\n";
    for(auto& s:f.sections){text+=L"["+s.name+L"]\r\n";for(auto& l:s.lines)text+=l+L"\r\n";}
    std::wstring dir=path.substr(0,path.find_last_of(L'\\'));
    CreateDirectoryW(dir.c_str(),nullptr);
    GUID g;CoCreateGuid(&g);wchar_t name[64];
    swprintf_s(name,L"\\%08lx%04x%04x.menu.tmp",g.Data1,g.Data2,g.Data3);
    std::wstring temp=dir+name;
    HANDLE h=CreateFileW(temp.c_str(),GENERIC_WRITE,0,nullptr,CREATE_NEW,FILE_ATTRIBUTE_NORMAL,nullptr);
    if(h==INVALID_HANDLE_VALUE)return false;
    DWORD put=0;const DWORD size=static_cast<DWORD>(text.size()*sizeof(wchar_t));
    bool ok=WriteFile(h,text.data(),size,&put,nullptr) && put==size;
    CloseHandle(h);
    for(int attempt=0;ok && attempt<5;++attempt){
        if(GetFileAttributesW(path.c_str())==INVALID_FILE_ATTRIBUTES){if(MoveFileExW(temp.c_str(),path.c_str(),0))return true;}
        else if(ReplaceFileW(path.c_str(),temp.c_str(),nullptr,REPLACEFILE_IGNORE_MERGE_ERRORS,nullptr,nullptr))return true;
        Sleep(100);
    }
    // a replacement that failed after taking the old file away (ReplaceFileW's ERROR_UNABLE_TO_MOVE_REPLACEMENT) leaves
    // the new contents only in the new file: then it is kept
    if(!ok || GetFileAttributesW(path.c_str())!=INVALID_FILE_ATTRIBUTES)DeleteFileW(temp.c_str());
    return false;
}
// One at a time with the settings app and its new-rule window (FileTint.Settings RulesFile.Locked): the menu holds this
// lock while it reads rules.ini, changes it and writes it back, so none writes over a change it has not read. ok: had
// within 2 s (or left by a holder that ended: the file is whole, written by replacing). One that cannot be opened (made
// by a program with more rights) counts as not had: whether another is writing cannot be told.
struct RulesLock {
    HANDLE h=nullptr;bool held=false,ok=false;
    RulesLock(){
        h=CreateMutexW(nullptr,FALSE,L"Local\\FileTint.Rules");
        if(!h){logtext("menu: rules lock not opened (error %lu)",GetLastError());return;}
        DWORD r=WaitForSingleObject(h,2000);
        ok=held=r==WAIT_OBJECT_0 || r==WAIT_ABANDONED;
        if(!ok)logtext("menu: rules lock not had in 2 s");
    }
    ~RulesLock(){if(held)ReleaseMutex(h);if(h)CloseHandle(h);}
    RulesLock(const RulesLock&)=delete;RulesLock& operator=(const RulesLock&)=delete;
};

// Items painted directly ([Item1], [Item2], ... in rules.ini, up to maxItems, read until the first missing number): before
// every rule. Skip: not painted, and no rule paints it either. An item is followed by its file number on its drive
// (FileId, Volume): renamed or moved on that drive, it is painted where it is now. A copy has another number and another
// path; on another drive the number is gone too. A malformed item is left out (not read more widely).
struct DirectItem {
    int section=0;                // N of [ItemN]
    std::wstring path;            // Path: where it was last known
    std::wstring now;             // where it is now; empty: not there to paint
    DWORD volume=0;               // Volume: the drive's serial number; 0 not checked (a network path)
    bool hasId=false;FILE_ID_128 id{}; // FileId; none: not followed (FAT, exFAT, a network path)
    Paint paint;bool skip=false;
    Paint dark;                   // DarkColor, DarkTextColor (dark.color 0: paint there too)
};
static thread_local std::vector<DirectItem> items;
static thread_local std::map<std::wstring,size_t,NoCase> itemAt; // where an item is now -> its index in items
static thread_local bool itemsInView; // the connected view may show an item (see itemsHere)
static thread_local LONGLONG resolveCalls,resolvedItems,resolveTicks; // diagnosis: what following the items costs
static bool hexBytes(const std::wstring& text,BYTE* out,size_t count){ // 2*count hex digits, first byte first
    if(text.size()!=count*2 || text.find_first_not_of(L"0123456789abcdefABCDEF")!=std::wstring::npos)return false;
    for(size_t i=0;i<count;++i)out[i]=static_cast<BYTE>(wcstoul(text.substr(i*2,2).c_str(),nullptr,16));
    return true;
}
// wide: with the items after a missing number too, which are not read (nor painted) until that number is filled
static std::vector<DirectItem> readItems(IniFile& f,bool wide=false){
    std::vector<DirectItem> result;
    const IniFile::Index named=f.index();
    for(int i=1,most=maxItems();i<=most;++i){
        IniFile::Section* s=IniFile::present(named,L"Item"+std::to_wstring(i));
        if(!s){if(wide)continue;break;}
        DirectItem item;item.section=i;
        item.path=IniFile::get(*s,L"Path");
        std::wstring skip=IniFile::get(*s,L"Skip"),colour=IniFile::get(*s,L"Color"),text=IniFile::get(*s,L"TextColor");
        std::wstring volume=IniFile::get(*s,L"Volume"),id=IniFile::get(*s,L"FileId");
        item.skip=skip==L"1";
        item.paint.color=hexColour(colour.c_str());
        if(!text.empty())item.paint.text=hexColour(text.c_str());
        // DarkColor and DarkTextColor as Color and TextColor; DarkTextColor counts only with DarkColor
        std::wstring dark=IniFile::get(*s,L"DarkColor"),darkText=IniFile::get(*s,L"DarkTextColor");
        item.dark.color=hexColour(dark.c_str());
        if(item.dark.color && !darkText.empty())item.dark.text=hexColour(darkText.c_str());
        // Gradient, EndColor and DarkEndColor as a rule's
        std::wstring gradient=IniFile::get(*s,L"Gradient"),end=IniFile::get(*s,L"EndColor"),darkEnd=IniFile::get(*s,L"DarkEndColor");
        const bool graded=gradient==L"horizontal" || gradient==L"vertical";
        if(graded){
            item.paint.end=hexColour(end.c_str());item.paint.vertical=item.dark.vertical=gradient==L"vertical";
            if(item.dark.color && !darkEnd.empty())item.dark.end=hexColour(darkEnd.c_str());
        }
        BYTE serial[4]{};
        if(item.path.size()>1024 || !fullPath(item.path) || (!skip.empty() && skip!=L"0" && !item.skip) || (!item.skip && !item.paint.color) ||
           (!colour.empty() && !item.paint.color) || (!text.empty() && !item.paint.text) ||
           (!dark.empty() && !item.dark.color) || (item.dark.color && !darkText.empty() && !item.dark.text) ||
           (!gradient.empty() && !graded) || (graded && !item.paint.end) || (graded && item.dark.color && !darkEnd.empty() && !item.dark.end) ||
           (!volume.empty() && !hexBytes(volume,serial,4)) || (!id.empty() && !hexBytes(id,item.id.Identifier,16)))continue;
        item.volume=static_cast<DWORD>(serial[0])<<24|static_cast<DWORD>(serial[1])<<16|static_cast<DWORD>(serial[2])<<8|serial[3];
        item.hasId=!id.empty();
        result.push_back(item);
    }
    return result;
}
// The drive of a path: "D:", or "\\server\share"; empty for anything else.
static std::wstring rootOf(const std::wstring& path){
    if(path.size()>=2 && path[1]==L':')return path.substr(0,2);
    if(path.size()>2 && path[0]==L'\\' && path[1]==L'\\'){
        size_t server=path.find(L'\\',2);
        if(server==std::wstring::npos)return L"";
        size_t share=path.find(L'\\',server+1);
        return share==std::wstring::npos?path:path.substr(0,share);
    }
    return L"";
}
// A drive letter on this PC's disks: its serial number is read, and items are followed there. A network drive is
// never asked (that could wait on the network).
static bool localDrive(const std::wstring& root){
    if(root.size()!=2)return false;
    UINT type=GetDriveTypeW((root+L"\\").c_str());
    return type==DRIVE_FIXED || type==DRIVE_REMOVABLE || type==DRIVE_RAMDISK;
}
// Where each item is now: found by its file number when it has one, else (or when the number is gone, as when a program
// saves by writing a new file in its place) at its last path. In the Recycle Bin, or on a drive whose serial number is
// not the item's (another USB stick under the same letter), it is not there. Reads no file's contents.
static void resolveItems(std::vector<DirectItem>& list){
    LARGE_INTEGER enter,leave;QueryPerformanceCounter(&enter);
    struct Drive {bool local=false,serialRead=false,opened=false;DWORD serial=0;HANDLE handle=INVALID_HANDLE_VALUE;};
    std::map<std::wstring,Drive,NoCase> drives;
    std::vector<wchar_t> buffer(1100);
    DWORD oldMode=0;SetThreadErrorMode(SEM_FAILCRITICALERRORS,&oldMode); // an empty card reader fails, without asking for a disk
    // the error mode and the drives' handles are put back on every way out (an allocation can throw)
    struct Restore {
        DWORD mode;std::map<std::wstring,Drive,NoCase>& drives;
        ~Restore(){SetThreadErrorMode(mode,nullptr);for(auto& d:drives)if(d.second.handle!=INVALID_HANDLE_VALUE)CloseHandle(d.second.handle);}
    } restore{oldMode,drives};
    for(auto& item:list){
        item.now.clear();
        const std::wstring root=rootOf(item.path);
        auto known=drives.find(root);
        if(known==drives.end()){
            Drive d;d.local=localDrive(root);
            if(d.local)d.serialRead=GetVolumeInformationW((root+L"\\").c_str(),nullptr,0,&d.serial,nullptr,nullptr,nullptr,0)!=0;
            known=drives.emplace(root,d).first;
        }
        Drive& d=known->second;
        if(d.local && item.volume && (!d.serialRead || d.serial!=item.volume))continue;
        if(d.local && item.hasId){
            if(!d.opened){
                d.opened=true;
                d.handle=CreateFileW((root+L"\\").c_str(),FILE_READ_ATTRIBUTES,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,nullptr,OPEN_EXISTING,FILE_FLAG_BACKUP_SEMANTICS,nullptr);
            }
            if(d.handle!=INVALID_HANDLE_VALUE){
                FILE_ID_DESCRIPTOR id{};id.dwSize=sizeof id;id.Type=ExtendedFileIdType;id.ExtendedFileId=item.id;
                HANDLE h=OpenFileById(d.handle,&id,FILE_READ_ATTRIBUTES,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,nullptr,FILE_FLAG_BACKUP_SEMANTICS);
                if(h!=INVALID_HANDLE_VALUE){
                    DWORD n=GetFinalPathNameByHandleW(h,buffer.data(),static_cast<DWORD>(buffer.size()),FILE_NAME_NORMALIZED|VOLUME_NAME_DOS);
                    CloseHandle(h);
                    if(n && n<buffer.size()){
                        std::wstring found(buffer.data(),n);
                        if(!found.compare(0,4,L"\\\\?\\"))found.erase(0,4);
                        const std::wstring bin=root+L"\\$Recycle.Bin\\";
                        if(found.size()>bin.size() && sameText(found.substr(0,bin.size()),bin))continue; // deleted: restoring it brings it back
                        item.now=found;
                        continue;
                    }
                }
            }
        }
        item.now=item.path;
    }
    QueryPerformanceCounter(&leave);++resolveCalls;resolvedItems+=list.size();resolveTicks+=leave.QuadPart-enter.QuadPart;
}
static std::map<std::wstring,size_t,NoCase> indexOf(const std::vector<DirectItem>& list){
    std::map<std::wstring,size_t,NoCase> at;
    for(size_t i=0;i<list.size();++i)if(!list[i].now.empty())at.emplace(list[i].now,i); // of two at one place, the first
    return at;
}
// The items in rules.ini, each where it is now, and the index of those places. rules.ini there but not read (loadIni's
// false), its folder not known, or not enough memory for them: false, as readRules sets *failed, and File Explorer's
// callbacks, which call this, see no exception.
static bool loadItems(std::vector<DirectItem>& list,std::map<std::wstring,size_t,NoCase>& at) try{
    IniFile f;
    std::wstring path=dataPath(L"rules.ini");
    if(path.empty() || !loadIni(path,f))return false;
    list=readItems(f);
    resolveItems(list);
    at=indexOf(list);
    return true;
}catch(...){return false;}
static void logItems(const char* what){
    if(items.empty() || logFolder().empty())return;
    logtext("%s: %zu item(s) painted directly",what,items.size());
    for(auto& item:items)
        logtext("%s item %d: \"%s\", now %s%s%s, %s, %s, colour %08lx, text colour %08lx (0 = theme), dark colour %08lx, dark text colour %08lx, gradient end %08lx / dark %08lx%s",what,item.section,utf8(item.path.c_str()).c_str(),
                item.now.empty()?"":"\"",item.now.empty()?"not there":utf8(item.now.c_str()).c_str(),item.now.empty()?"":"\"",
                item.hasId?"followed by its file number":"by its path only",item.skip?"not painted":"painted",item.paint.color,item.paint.text,item.dark.color,item.dark.text,
                item.paint.end,item.dark.end,!item.paint.end?"":item.paint.vertical?" top to bottom":" left to right");
}
// Which a row's decision names: a rule (0 and up), an item painted directly (-100 and down), or nothing (-1).
static int itemChoice(size_t i){return -100-static_cast<int>(i);}
static bool paints(int which){return which>=0 || which<=-100;}
static thread_local void *rowType, *hostNode;
static thread_local bool learned; // this window has connected once, so rowType is known
static thread_local bool ready;
// The watched container went away while the list window stayed (switching to tiles rebuilds it): connect again,
// with every self-check, at the list's next paint. Rows painted so far keep their color until then.
static thread_local bool reconnectPending;
static HRESULT colorRow(HWND candidate=nullptr);
static thread_local HWND listWindow,hostWindow;
// dui70.dll exports. Their decorated names carry the parameter types, so a changed signature fails to resolve.
static void* (*focusedHost)();
static HWND (*hostWindowOf)(void*);
static void* (*hitNode)(void*,POINT*);
static void* (*parentNode)(void*);
static HRESULT (*applyColor)(void*,DWORD);
static HRESULT (*clearColor)(void*,const void*);
static const void* (*background)();
static const void* (*childrenPropertyOf)();
static void* (*valueChildren)(void*);
static void* (*getChildren)(void*,void**);
static void (*releaseValue)(void*);
static const wchar_t* (*accessibleName)(void*,void**);
struct ElementListener;
static HRESULT (*addListener)(void*,ElementListener*);
static void (*removeListener)(void*,ElementListener*);
// Text colour exports. They are optional: without SetForegroundColor or ForegroundProp rows get their background only,
// and without GetForegroundColor the read-back repair (repairText) stays off.
static HRESULT (*applyForeground)(void*,DWORD);
static const void* (*foregroundProp)();
static const void* (*foregroundOf)(void*,void**);
static bool textUsable(){return applyForeground && foregroundProp;}
static void resolveTextExports(){
    HMODULE module=GetModuleHandleW(L"dui70.dll");
    const struct {void* slot;const char* name;} wanted[]={
        {&applyForeground,"?SetForegroundColor@Element@DirectUI@@QEAAJK@Z"},
        {&foregroundProp,"?ForegroundProp@Element@DirectUI@@SAPEBUPropertyInfo@2@XZ"},
        {&foregroundOf,"?GetForegroundColor@Element@DirectUI@@QEAAPEBUFill@2@PEAPEAVValue@2@@Z"},
    };
    const char* missing=nullptr;
    for(auto& w:wanted){
        FARPROC address=module?GetProcAddress(module,w.name):nullptr;
        if(!address && !missing)missing=w.name;
        memcpy(w.slot,&address,sizeof address);
    }
    static LONG told;
    if(missing && !InterlockedExchange(&told,1))
        logtext("text colour: dui70.dll export %s is missing, %s",missing,textUsable()?"no read-back repair":"background only");
}
// Selected and mouse-over rows. File Explorer shows them in the row's background, which a painted row's own colour
// hides, so a painted row gets a blue border instead (showState) and its colour a little deeper (updateBound). Optional
// too: without one of these exports painted rows show no state, as before.
static bool (*isSelected)(void*);
static bool (*hasMouse)(void*);
static const void* (*selectedProp)();
static const void* (*mouseWithinProp)();
static HRESULT (*applyBorder)(void*,int,int,int,int);
static HRESULT (*applyBorderColor)(void*,DWORD);
static const void* (*borderProp)();
static const void* (*borderColorProp)();
static const RECT* (*paddingOf)(void*,void**);
static const RECT* (*marginOf)(void*,void**);
static HRESULT (*applyPadding)(void*,int,int,int,int);
static HRESULT (*applyMargin)(void*,int,int,int,int);
static const void* (*paddingProp)();
static const void* (*marginProp)();
static bool stateUsable(){
    return isSelected && hasMouse && selectedProp && mouseWithinProp && applyBorder && applyBorderColor && borderProp && borderColorProp &&
        paddingOf && marginOf && applyPadding && applyMargin && paddingProp && marginProp;
}
// a row's state as a painted row shows it: 2 selected, 1 under the mouse, 0 neither or when the state cannot be read
static int rowState(void* row){return !stateUsable()?0:isSelected(row)?2:hasMouse(row)?1:0;}
static void resolveStateExports(){
    HMODULE module=GetModuleHandleW(L"dui70.dll");
    const struct {void* slot;const char* name;} wanted[]={
        {&isSelected,"?GetSelected@Element@DirectUI@@QEAA_NXZ"},
        {&hasMouse,"?GetMouseWithin@Element@DirectUI@@QEAA_NXZ"},
        {&selectedProp,"?SelectedProp@Element@DirectUI@@SAPEBUPropertyInfo@2@XZ"},
        {&mouseWithinProp,"?MouseWithinProp@Element@DirectUI@@SAPEBUPropertyInfo@2@XZ"},
        {&applyBorder,"?SetBorderThickness@Element@DirectUI@@QEAAJHHHH@Z"},
        {&applyBorderColor,"?SetBorderColor@Element@DirectUI@@QEAAJK@Z"},
        {&borderProp,"?BorderThicknessProp@Element@DirectUI@@SAPEBUPropertyInfo@2@XZ"},
        {&borderColorProp,"?BorderColorProp@Element@DirectUI@@SAPEBUPropertyInfo@2@XZ"},
        {&paddingOf,"?GetPadding@Element@DirectUI@@QEAAPEBUtagRECT@@PEAPEAVValue@2@@Z"},
        {&marginOf,"?GetMargin@Element@DirectUI@@QEAAPEBUtagRECT@@PEAPEAVValue@2@@Z"},
        {&applyPadding,"?SetPadding@Element@DirectUI@@QEAAJHHHH@Z"},
        {&applyMargin,"?SetMargin@Element@DirectUI@@QEAAJHHHH@Z"},
        {&paddingProp,"?PaddingProp@Element@DirectUI@@SAPEBUPropertyInfo@2@XZ"},
        {&marginProp,"?MarginProp@Element@DirectUI@@SAPEBUPropertyInfo@2@XZ"},
    };
    const char* missing=nullptr;
    for(auto& w:wanted){
        FARPROC address=module?GetProcAddress(module,w.name):nullptr;
        if(!address && !missing)missing=w.name;
        memcpy(w.slot,&address,sizeof address);
    }
    static LONG told;
    if(missing && !InterlockedExchange(&told,1))logtext("row state: dui70.dll export %s is missing, painted rows show no selection",missing);
}
// Two colours in a row's background (gradient rules and items), from its first colour to its second: optional, and not
// documented. Fill type 0 goes left to right and 1 top to bottom (measured on 26100, results-six-gradient-g1, with the
// selection border and state shading as for one colour); other types draw other things or ended File Explorer, so only
// these two are used. Without it a gradient paints its first colour.
static HRESULT (*applyGradient)(void*,DWORD,DWORD,BYTE);
static void resolveGradientExport(){
    HMODULE module=GetModuleHandleW(L"dui70.dll");
    const char* name="?SetBackgroundColor@Element@DirectUI@@QEAAJKKE@Z";
    FARPROC address=module?GetProcAddress(module,name):nullptr;
    memcpy(&applyGradient,&address,sizeof address);
    static LONG told;
    if(!address && !InterlockedExchange(&told,1))logtext("gradient: dui70.dll export %s is missing, gradients paint their first colour",name);
}
// a row's background for its paint, at a state step (shaded): both colours of a gradient deeper by the same step; a
// gradient the export does not set paints its first colour
static HRESULT applyPaint(void* node,const Paint& paint,int step){
    if(paint.end && applyGradient){
        const HRESULT hr=applyGradient(node,shaded(paint.color,step),shaded(paint.end,step),paint.vertical?1:0);
        if(SUCCEEDED(hr))return hr;
        static LONG told;
        if(!InterlockedExchange(&told,1))logtext("gradient: SetBackgroundColor with two colours failed (%08lx), its first colour tried instead",hr);
    }
    return applyColor(node,shaded(paint.color,step));
}
static void setText(void* row,DWORD text);
static void repairText(void* row);
static const char* resolveExports(){
    HMODULE module=GetModuleHandleW(L"dui70.dll");
    if(!module)return "dui70.dll";
    const struct {void* slot;const char* name;} wanted[]={
        {&focusedHost,"?GetFocusedHWNDElement@HWNDElement@DirectUI@@SAPEAV12@XZ"},
        {&hostWindowOf,"?GetHWND@HWNDElement@DirectUI@@UEAAPEAUHWND__@@XZ"},
        {&hitNode,"?ElementFromPoint@HWNDElement@DirectUI@@QEAAPEAVElement@2@PEAUtagPOINT@@@Z"},
        {&parentNode,"?GetParent@Element@DirectUI@@QEAAPEAV12@XZ"},
        {&applyColor,"?SetBackgroundColor@Element@DirectUI@@QEAAJK@Z"},
        {&clearColor,"?RemoveLocalValue@Element@DirectUI@@QEAAJPEBUPropertyInfo@2@@Z"},
        {&background,"?BackgroundProp@Element@DirectUI@@SAPEBUPropertyInfo@2@XZ"},
        {&childrenPropertyOf,"?ChildrenProp@Element@DirectUI@@SAPEBUPropertyInfo@2@XZ"},
        {&valueChildren,"?GetElementList@Value@DirectUI@@QEAAPEAV?$DynamicArray@PEAVElement@DirectUI@@$0A@@2@XZ"},
        {&getChildren,"?GetChildren@Element@DirectUI@@QEAAPEAV?$DynamicArray@PEAVElement@DirectUI@@$0A@@2@PEAPEAVValue@2@@Z"},
        {&releaseValue,"?Release@Value@DirectUI@@QEAAXXZ"},
        {&accessibleName,"?GetAccName@Element@DirectUI@@QEAAPEBGPEAPEAVValue@2@@Z"},
        {&addListener,"?AddListener@Element@DirectUI@@QEAAJPEAUIElementListener@2@@Z"},
        {&removeListener,"?RemoveListener@Element@DirectUI@@QEAAXPEAUIElementListener@2@@Z"},
    };
    for(auto& w:wanted){
        FARPROC address=GetProcAddress(module,w.name);
        if(!address)return w.name;
        memcpy(w.slot,&address,sizeof address);
    }
    resolveTextExports();
    resolveStateExports();
    resolveGradientExport();
    return nullptr;
}
// The file name of a row is the row element's accessible name, the same text UI Automation reports for it.
// (Explorer's own index for a row counts in name order while the public folder view counts in screen order,
// so an index cannot name a row once the view is sorted or grouped differently.)
static std::wstring rowName(void* node){
#ifdef GUARD_TEST_NAME
    node=parentNode(node);
#endif
    void* value=nullptr;
    const wchar_t* text=accessibleName(node,&value);
    std::wstring name=text?text:L"";
    if(value)releaseValue(value);
    return name;
}
static thread_local LONGLONG nameCalls,nameTicks; // diagnosis: what the name lookup costs
// Modified date and size come from the folder view's own item for the row, found by the row's name: the values
// Explorer shows in those columns, kept in the item, so nothing is read from disk. The view is the active shell view,
// among this thread's tabs, whose window is the connected list's parent (check view); check details compares what
// the item gives with the row on screen. These are public shell calls: no new read of Explorer's private memory.
static const PROPERTYKEY sizeKey={{0xB725F130,0x47EF,0x101A,{0xA5,0xF1,0x02,0x60,0x8C,0x9E,0xEB,0xAC}},12};     // System.Size
static const PROPERTYKEY modifiedKey={{0xB725F130,0x47EF,0x101A,{0xA5,0xF1,0x02,0x60,0x8C,0x9E,0xEB,0xAC}},14}; // System.DateModified
static bool sameKey(const PROPERTYKEY& a,const PROPERTYKEY& b){return a.pid==b.pid && IsEqualGUID(a.fmtid,b.fmtid);}
// This thread's tabs, one per helper object (Loader) while it has its site, linked through those objects: listing a tab
// takes no memory, so none goes unlisted for want of it.
struct Tab {ComPtr<IShellBrowser> browser;Tab* next=nullptr;DWORD thread=0;}; // thread: the one whose list holds it
static thread_local Tab* tabs;
static size_t tabCount(){size_t n=0;for(Tab* t=tabs;t;t=t->next)++n;return n;}
// the browser of this thread's tab i (from 0), held, or none: the tabs are walked by number, so a tab closed during a
// shell call made with one (a message that call lets through) is neither used nor stepped past afterwards
static ComPtr<IShellBrowser> tabAt(size_t i){Tab* t=tabs;while(t && i--)t=t->next;return t?t->browser:nullptr;}
// the active shell view of the tab whose view window is the list's parent (SHELLDLL_DefView), or none
static ComPtr<IShellView> viewOf(HWND list){
    HWND parent=GetParent(list);
    for(size_t i=0;;++i){
        ComPtr<IShellBrowser> browser=tabAt(i);if(!browser)break;
        ComPtr<IShellView> view;HWND window=nullptr;
        if(SUCCEEDED(browser->QueryActiveShellView(&view)) && view && SUCCEEDED(view->GetWindow(&window)) && window==parent)return view;
    }
    return nullptr;
}
static thread_local ComPtr<IFolderView2> folderView;             // the connected list's view, when a rule needs item data or a folder
// Folder rules. viewFolder: the connected view's folder, without a trailing backslash, when it is a file-system folder.
// viewMixed: the view has no such folder (search results, a library, This PC, inside a zip file), so each item's own
// folder counts, read from the item. viewSought: this connection looked for its view (folderView stays empty when none
// was found: then folder rules paint nothing). folderRead: the view's folder was read (viewFolder and viewMixed hold
// it). itemsChecked: check details passed on this connection; cellsChecked: and compared the date and size cells.
// namesAsShown: name rules have no item data in this list (no view found, or check details refused it while no rule of
// date, size or a mixed view's folder needed it): a row is decided from the name it shows where that tells (see
// shownMeets), and is not painted where only the item could tell (no later rule takes it).
static thread_local std::wstring viewFolder;
static thread_local bool viewMixed,viewSought,folderRead,itemsChecked,cellsChecked,namesAsShown;
static bool itemsNeeded(){return needsItems() || anyNames() || (viewMixed && anyFolder()) || itemsInView;}
static bool viewDependent(){return needsItems() || anyNames() || anyFolder() || !items.empty();}
// A folder (without a trailing backslash) a rule's folder takes: that folder, or with Subfolders one inside it.
// Letter case does not count, as in Windows paths.
static bool within(const std::wstring& own,bool subfolders,const std::wstring& folder){
    if(folder.size()<own.size() || (folder.size()>own.size() && (!subfolders || folder[own.size()]!=L'\\')))return false;
    return CompareStringOrdinal(folder.c_str(),static_cast<int>(own.size()),own.c_str(),static_cast<int>(own.size()),TRUE)==CSTR_EQUAL;
}
static bool inFolder(const GlobalRule& rule,const std::wstring& folder){return within(rule.folder,rule.subfolders,folder);}
// a folder one of the rule's excluded folders takes (the same way)
static bool skips(const GlobalRule& rule,const std::wstring& folder){
    return std::any_of(rule.excluded.begin(),rule.excluded.end(),[&](const std::pair<std::wstring,bool>& s){return within(s.first,s.second,folder);});
}
// An item's own path without a trailing backslash: empty when it has none (inside a zip file).
static std::wstring itemPath(IShellItem* item){
    PWSTR text=nullptr;std::wstring path;
    if(SUCCEEDED(item->GetDisplayName(SIGDN_FILESYSPATH,&text)) && text){path=text;CoTaskMemFree(text);}
    if(!path.empty() && path.back()==L'\\')path.pop_back();
    return path;
}
// Whether the connected view may show an item painted directly: a view without a folder of its own (search results, a
// library), or one on the drive of an item. Only there each row's path is looked up.
static bool itemsHere(){
    if(items.empty() || !folderRead)return false;
    if(viewMixed)return true;
    const std::wstring root=rootOf(viewFolder);
    for(auto& item:items)if(sameText(rootOf(item.path),root))return true;
    return false;
}
// Reads the connected view's folder (viewFolder, viewMixed). A folder whose items are files (not a zip file, which is a
// stream) gives its path; anything else makes the view mixed.
static void readViewFolder(){
    viewFolder.clear();viewMixed=true;folderRead=true;
    ComPtr<IPersistFolder2> persist;PIDLIST_ABSOLUTE id=nullptr;
    if(FAILED(folderView->GetFolder(IID_PPV_ARGS(&persist))) || FAILED(persist->GetCurFolder(&id)) || !id)return;
    ComPtr<IShellItem> item;SFGAOF attributes=0;PWSTR text=nullptr;
    if(SUCCEEDED(SHCreateItemFromIDList(id,IID_PPV_ARGS(&item))) && SUCCEEDED(item->GetAttributes(SFGAO_FILESYSTEM|SFGAO_STREAM,&attributes)) &&
       (attributes&(SFGAO_FILESYSTEM|SFGAO_STREAM))==SFGAO_FILESYSTEM && SUCCEEDED(item->GetDisplayName(SIGDN_FILESYSPATH,&text)) && text){
        viewFolder=text;CoTaskMemFree(text);
        if(!viewFolder.empty() && viewFolder.back()==L'\\')viewFolder.pop_back();
        viewMixed=viewFolder.empty();
    }
    CoTaskMemFree(id);
}
static thread_local std::map<std::wstring,std::vector<int>> itemIndex; // display name -> view positions
static thread_local int indexedCount=-1;
static thread_local ULONGLONG indexedAt;
static thread_local LONGLONG itemCalls,itemTicks,indexBuilds,indexTicks; // diagnosis: what item lookups cost
struct ItemVerdict {std::wstring name;int rule;ULONGLONG at;}; // rule: the index of the rule met, -1 none
static thread_local std::map<void*,ItemVerdict> itemVerdicts; // row -> its last decision from item data
static std::wstring itemName(IShellItem* item){
    PWSTR text=nullptr;std::wstring name;
    if(SUCCEEDED(item->GetDisplayName(SIGDN_PARENTRELATIVE,&text)) && text){name=text;CoTaskMemFree(text);}
    return name;
}
// Set while a call runs, and as it was before on every way out of it (one that throws too; done: earlier).
struct Flag {
    bool& on;
    const bool was;
    explicit Flag(bool& flag):on(flag),was(flag){on=true;}
    void done(){on=was;}
    ~Flag(){on=was;}
};
// False: the view's items could not be counted, or not enough memory for the index. Then there is no index and no item
// is found at its place, as before the first one (the next lookup builds it again), and File Explorer's callbacks, which
// call this, see no exception.
static bool buildIndex() try{
    // a renamed or moved item is found again here: its new name is not in the index, so the index is built again
    if(itemsInView){resolveItems(items);itemAt=indexOf(items);}
    LARGE_INTEGER enter,leave;QueryPerformanceCounter(&enter);
    itemIndex.clear();indexedCount=-1;indexedAt=GetTickCount64();
    int count=0;
    if(!folderView)return true;
    // shell items pump messages: the list closed meanwhile releases the view (listPaint), so it is read from a copy
    const ComPtr<IFolderView2> view=folderView;
    if(FAILED(view->ItemCount(SVGIO_ALLVIEW,&count)))return false;
    for(int i=0;i<count;++i){
        ComPtr<IShellItem> item;
        if(FAILED(view->GetItem(i,IID_PPV_ARGS(&item))))continue;
#ifdef GUARD_TEST_ITEM
        itemIndex[itemName(item.Get())].push_back((i+1)%count); // guard test: every name points at the next item
#else
        itemIndex[itemName(item.Get())].push_back(i);
#endif
    }
    indexedCount=count;
    QueryPerformanceCounter(&leave);++indexBuilds;indexTicks+=leave.QuadPart-enter.QuadPart;
    return true;
}catch(...){itemIndex.clear();indexedCount=-1;itemAt.clear();return false;}
// The name condition on a text: no names, or the text contains, starts with or is one of them, letter case aside unless
// the rule matches it.
static bool wordMeets(int match,bool matchCase,const std::wstring& w,const std::wstring& text){
    if(match==2)return matchCase?text==w:sameText(text,w);
    return FindStringOrdinal(match?FIND_STARTSWITH:FIND_FROMSTART,text.c_str(),static_cast<int>(text.size()),w.c_str(),static_cast<int>(w.size()),!matchCase)>=0;
}
static bool wordsMeet(const GlobalRule& rule,const std::wstring& text){
    if(rule.words.empty())return true;
    for(auto& w:rule.words)if(wordMeets(rule.match,rule.matchCase,w,text))return true;
    return false;
}
// Whether a rule comparing the name without its extension can meet a row named this: that name begins the row's name.
static bool mayMeet(const GlobalRule& rule,const std::wstring& name){
    if(rule.words.empty() || rule.withExtension)return true;
    for(auto& w:rule.words)if(wordMeets(rule.match?1:0,rule.matchCase,w,name))return true;
    return false;
}
// What the item tells about a row's name. A row shows a file's name with its extension or without, as Explorer's
// settings say for that type: the item's own file name tells which, and gives the extension (after the last dot, not a
// leading one). A folder has none; a zip file is a folder and a stream, so a file. A name of its own (a translated
// one from desktop.ini) shows the extension when it ends with it, unless it is the file name without it.
struct ItemFacts {bool folder=false,shown=false;std::wstring extension;};
static bool readFacts(IShellItem2* item,const std::wstring& name,ItemFacts& facts){
    SFGAOF attributes=0;
    if(FAILED(item->GetAttributes(SFGAO_FOLDER|SFGAO_STREAM,&attributes)))return false;
    facts.folder=(attributes&(SFGAO_FOLDER|SFGAO_STREAM))==SFGAO_FOLDER;
    if(facts.folder)return true;
    PWSTR text=nullptr;std::wstring file;
    if((SUCCEEDED(item->GetDisplayName(SIGDN_FILESYSPATH,&text)) || SUCCEEDED(item->GetDisplayName(SIGDN_PARENTRELATIVEPARSING,&text))) && text){
        file=text;CoTaskMemFree(text);
    }
    file=file.substr(file.find_last_of(L'\\')+1); // the whole text when it has no backslash
    if(file.empty())return false; // no file name: its extension is not known
    size_t dot=file.find_last_of(L'.');
    if(dot==std::wstring::npos || dot==0 || dot+1==file.size())return true;
    facts.extension=file.substr(dot+1);
    const size_t tail=facts.extension.size()+1;
    facts.shown=name==file || (name!=file.substr(0,dot) && name.size()>tail && name[name.size()-tail]==L'.' &&
        CompareStringOrdinal(name.c_str()+name.size()-facts.extension.size(),static_cast<int>(facts.extension.size()),
                             facts.extension.c_str(),static_cast<int>(facts.extension.size()),TRUE)==CSTR_EQUAL);
    return true;
}
// The text a rule's names are compared with: the row's name without the extension, or with it.
static std::wstring nameText(const GlobalRule& rule,const std::wstring& name,const ItemFacts& facts){
    if(facts.extension.empty())return name;
    if(facts.shown)return rule.withExtension?name:name.substr(0,name.size()-facts.extension.size()-1);
    return rule.withExtension?name+L"."+facts.extension:name;
}
// namesAsShown: whether a rule meets a row, as far as its name tells without the item. 1 it does, 0 it does not, -1
// that depends on what only the item tells (file or folder, the extension, whether the name shows it). Without the
// extension the name is the row's name or that without its last ".part"; with it, the row's name or that followed by
// "." and the extension.
static int shownMeets(const GlobalRule& rule,const std::wstring& name){
    int named=rule.words.empty()?1:0;
    size_t dot=name.find_last_of(L'.');
    const bool part=dot!=std::wstring::npos && dot>0 && dot+1<name.size();
    const std::wstring base=part?name.substr(0,dot):name;
    for(auto& w:rule.words){
        if(rule.withExtension){
            if(rule.match<2 && wordMeets(rule.match,rule.matchCase,w,name)){named=1;break;}
            if(rule.match==0 || wordMeets(1,rule.matchCase,name,w))named=-1;
            continue;
        }
        // contains or starts with: what the shorter name meets, the longer one meets too; "is" holds for one at most
        const bool inName=wordMeets(rule.match,rule.matchCase,w,name),inBase=wordMeets(rule.match,rule.matchCase,w,base);
        if(inBase && (rule.match<2 || !part)){named=1;break;}
        if(inName || inBase)named=-1;
    }
    if(!named)return 0;
    return rule.kind || !rule.extensions.empty()?-1:named;
}
static bool extensionMeets(const GlobalRule& rule,const ItemFacts& facts){
    if(rule.extensions.empty())return true;
    for(auto& e:rule.extensions)
        if(CompareStringOrdinal(e.c_str(),static_cast<int>(e.size()),facts.extension.c_str(),static_cast<int>(facts.extension.size()),TRUE)==CSTR_EQUAL)return true;
    return false;
}
// The local day (yyyymmdd) of a file time, or 0 when it cannot be told, as .NET's ToLocalTime in the settings app: with
// the daylight saving dates of the local year where the time zone has them by year, and standard time all year when
// automatic daylight saving time is turned off. A year's rules are read once, again when the year or the time zone
// changes.
static int localDay(ULONGLONG modified){
    FILETIME t{static_cast<DWORD>(modified),static_cast<DWORD>(modified>>32)};SYSTEMTIME utc,local;
    DYNAMIC_TIME_ZONE_INFORMATION zone;
    if(!FileTimeToSystemTime(&t,&utc) || GetDynamicTimeZoneInformation(&zone)==TIME_ZONE_ID_INVALID)return 0;
    static thread_local DYNAMIC_TIME_ZONE_INFORMATION readZone;
    static thread_local TIME_ZONE_INFORMATION ofYear;
    static thread_local WORD readYear;
    // GetTimeZoneInformationForYear takes the local year: the UTC year's rules first, the local year's when it is another
    WORD year=utc.wYear;
    for(int pass=0;pass<2;++pass){
        if(readYear!=year || wcscmp(readZone.TimeZoneKeyName,zone.TimeZoneKeyName) || readZone.DynamicDaylightTimeDisabled!=zone.DynamicDaylightTimeDisabled){
            if(!GetTimeZoneInformationForYear(year,&zone,&ofYear)){readYear=0;return 0;}
            if(zone.DynamicDaylightTimeDisabled)ofYear.StandardDate.wMonth=ofYear.DaylightDate.wMonth=0; // no daylight saving
            readZone=zone;readYear=year;
        }
        if(!SystemTimeToTzSpecificLocalTime(&ofYear,&utc,&local))return 0;
        if(local.wYear==year)break;
        year=local.wYear;
    }
    return local.wYear*10000+local.wMonth*100+local.wDay;
}
// The first rule this name and item meet in the connected view: its index, or -1. The item's kind and extension, date,
// size and (in a mixed view) folder are read once, when a rule asks. A row's name without a dot is its name without the
// extension, so a rule of names alone decides it from the name. item null: no item data here (no rule needs it, or
// namesAsShown), so the name decides as far as it tells (shownMeets), and -2 where it does not.
// -2 when a read fails: a later rule must not take the row in place of one that could not be decided. An item without
// the value (a folder's size, both values of a drive, the folder of an item without a path) reads as empty, without
// failing, and does not meet that rule.
// set: the rules in order; mixed and folder: as viewMixed and viewFolder (the File Explorer menu passes mixed, so each
// item's own folder counts).
static int ruleFor(const std::vector<GlobalRule>& set,const std::wstring& name,IShellItem2* item,bool mixed,const std::wstring& folder){
    PROPVARIANT v;
    int timeKnown=-1,sizeKnown=-1,folderKnown=-1,factsKnown=-1; // -1 not read yet
    // ownFolder: the folder the item is in, from its own path; none (folderKnown 0) inside a zip file and for a drive
    ULONGLONG modified=0,now=0,size=0;
    int day=-1; // the local day it was modified on as yyyymmdd; 0 when that cannot be told, -1 not worked out yet
    std::wstring ownFolder;
    ItemFacts facts;
    const bool dotted=name.find(L'.')!=std::wstring::npos;
    for(size_t i=0;i<set.size();++i){
        const GlobalRule& rule=set[i];
        // a rule that needs the item's date or size cannot be told without it (namesAsShown is set only while no rule
        // needs one, but a sweep already under way may meet a rule added meanwhile)
        if(!item){const int shown=shownMeets(rule,name);if(shown<0)return -2;if(!shown)continue;if(rule.needsItem())return -2;}
        else if(rule.needsFacts() || (dotted && !rule.words.empty())){
            if(!mayMeet(rule,name))continue;
            if(factsKnown<0){if(!readFacts(item,name,facts))return -2;factsKnown=1;}
            if((rule.kind && (rule.kind==2)!=facts.folder) || !extensionMeets(rule,facts) || !wordsMeet(rule,nameText(rule,name,facts)))continue;
        }else if(!wordsMeet(rule,name))continue;
        if(!rule.folder.empty() || !rule.excluded.empty()){
            // a folder of [Exclude], or a rule for every folder that leaves some out: where the folder is not known,
            // whether it is left out cannot be told, so no paint (and no later rule takes the row)
            const bool unsure=rule.none || rule.folder.empty();
            // no view found: viewFolder is empty and meets nothing, but whether it is excluded cannot be told: no paint
            if(!mixed){if(unsure && folder.empty())return -1;if((!rule.folder.empty() && !inFolder(rule,folder)) || skips(rule,folder))continue;}
            else{
                if(folderKnown==-1){
                    // a file or folder whose path cannot be read, or an item that does not tell whether it is one (-2):
                    // whether it is in an excluded folder cannot be told
                    const std::wstring path=itemPath(item);SFGAOF attributes=0;
                    const size_t last=path.find_last_of(L'\\');
                    ownFolder=last==std::wstring::npos?L"":path.substr(0,last);
                    folderKnown=!ownFolder.empty()?1:path.empty() && (FAILED(item->GetAttributes(SFGAO_FILESYSTEM,&attributes)) || (attributes&SFGAO_FILESYSTEM))?-2:0;
                }
                if(folderKnown==-2 && unsure)return -1;
                if(!rule.folder.empty() && (folderKnown<=0 || !inFolder(rule,ownFolder)))continue;
                if(folderKnown>0 && skips(rule,ownFolder))continue; // inside a zip file or a drive: not in a folder left out
            }
        }
        if(rule.withinDays || rule.beforeDays || rule.fromDay || rule.untilDay){
            if(timeKnown<0){
                PropVariantInit(&v);
                if(FAILED(item->GetProperty(modifiedKey,&v)))return -2;
                timeKnown=v.vt==VT_FILETIME;
                modified=timeKnown?(static_cast<ULONGLONG>(v.filetime.dwHighDateTime)<<32|v.filetime.dwLowDateTime):0;
                PropVariantClear(&v);
                FILETIME nowTime;GetSystemTimeAsFileTime(&nowTime);
                now=static_cast<ULONGLONG>(nowTime.dwHighDateTime)<<32|nowTime.dwLowDateTime;
            }
            if(!timeKnown)continue;
            // modified in the last n whole days of 24 h (100 ns units); within and before together: between the two
            auto recent=[&](int n){ULONGLONG span=static_cast<ULONGLONG>(n)*864000000000ULL;return now<span || modified>=now-span;};
            if(rule.withinDays && !recent(rule.withinDays))continue;
            if(rule.beforeDays && recent(rule.beforeDays))continue;
            // days of the month, both included: the day it was modified on in the time zone set now
            if(rule.fromDay || rule.untilDay){
                if(day<0)day=localDay(modified);
                if(!day || (rule.fromDay && day<rule.fromDay) || (rule.untilDay && day>rule.untilDay))continue;
            }
        }
        if(rule.minSize || rule.maxSize){
            if(sizeKnown<0){
                PropVariantInit(&v);
                if(FAILED(item->GetProperty(sizeKey,&v)))return -2;
                sizeKnown=v.vt==VT_UI8; // a folder has no size
                size=sizeKnown?v.uhVal.QuadPart:0;
                PropVariantClear(&v);
            }
            if(!sizeKnown || (rule.minSize && size<rule.minSize) || (rule.maxSize && size>rule.maxSize))continue;
        }
        return rule.none?-1:static_cast<int>(i); // in an excluded folder no rule for every folder is reached
    }
    return -1;
}
// The item painted directly at an item's path: its index in items, or -1.
static int directItem(IShellItem* item){
    auto found=itemAt.find(itemPath(item));
    return found==itemAt.end()?-1:static_cast<int>(found->second);
}
// What paints a row in the connected view: an item painted directly first (where the view may show one), then the
// rules. An item set not to be painted gives -1, so no rule takes it either.
static int firstRule(const std::wstring& name,IShellItem2* item){
    if(item && itemsInView){
        const int direct=directItem(item);
        if(direct>=0)return items[direct].skip?-1:itemChoice(direct);
    }
    return ruleFor(rules,name,item,viewMixed,viewFolder);
}
// Whether itemConditions' last -2 came from same-named items that were all read and disagree (not from a read)
static thread_local bool namesakesDiffer;
// The index of the first rule the view's item of this name meets, -1: none, -2: unknown (no view, no item of that name,
// a read that failed, or same-named items, as with hidden extensions, that disagree). index false: an index that does
// not tell is not built again (-2).
static int itemConditions(const std::wstring& name,bool index=true){
    namesakesDiffer=false;
    if(!folderView)return -2;
    // shell items pump messages: the list closed meanwhile releases the view and clears the index (listPaint), so both are
    // read from copies here, and a view changed meanwhile tells nothing (-2)
    const ComPtr<IFolderView2> view=folderView;
    LARGE_INTEGER enter,leave;QueryPerformanceCounter(&enter);
    int result=-2;
    for(int attempt=0;attempt<2 && folderView.Get()==view.Get();++attempt){
        int count=0;
        if(FAILED(view->ItemCount(SVGIO_ALLVIEW,&count)))break;
        bool stale=count!=indexedCount;
        auto found=stale?itemIndex.end():itemIndex.find(name);
        if(found!=itemIndex.end()){
            const std::vector<int> places=found->second;
            int verdict=-3; // -3 no item yet
            bool unread=false;
            for(int i:places){
                ComPtr<IShellItem2> item;
                if(folderView.Get()!=view.Get() || FAILED(view->GetItem(i,IID_PPV_ARGS(&item))) || itemName(item.Get())!=name){stale=true;break;}
                int v=firstRule(name,item.Get());
                unread|=v==-2;
                // one rule's copies for its folders (readRules) are the same decision
                if(verdict==-3)verdict=v;else if(verdict!=v && !(verdict>=0 && v>=0 && rules[verdict].section==rules[v].section))verdict=-2;
            }
            if(folderView.Get()!=view.Get())break;
            if(!stale){
                result=verdict==-3?-2:verdict;
                namesakesDiffer=verdict==-2 && !unread;
                static thread_local int told;
                if(result==-2 && told++<3)logtext("item data: %zu items named \"%s\" disagree or could not be read: not painted",places.size(),utf8(name.c_str()).c_str());
                break;
            }
        }
        // positions moved (sorting, a new or renamed file) or the name is missing: index again, at most every 250 ms
        // unless the item count changed
        if(attempt || !index || (!stale && GetTickCount64()-indexedAt<250))break;
        buildIndex();
    }
    QueryPerformanceCounter(&leave);++itemCalls;itemTicks+=leave.QuadPart-enter.QuadPart;
    return result;
}
// UI Automation and shell items pump messages, so a rule change can arrive while a row is being decided or a list
// connected, which hold the rules and the item index meanwhile: it waits until they are done, then comes again.
static thread_local int deciding;
static thread_local bool changeWaiting;
static UINT ruleChangedMessage();
// A connection put off while a row was decided (colorRow): tried again once nothing is decided, as a view event does
static thread_local bool connectOwed;
static void connectLater();
struct Deciding {
    Deciding(){++deciding;}
    ~Deciding(){
        if(!--deciding && changeWaiting && IsWindow(frame) && PostMessageW(frame,ruleChangedMessage(),0,0))changeWaiting=false;
        if(!deciding && connectOwed)connectLater();
    }
};
static thread_local unsigned detached; // rows and containers gone so far (RowListener::detach)
// The index of the first rule a row meets, or -1. The name alone decides when the first rule whose name condition holds
// needs neither item data nor a folder, and the name alone tells that a rule comparing names cannot meet the row (see
// mayMeet). A row's name with a dot needs the item to tell its extension. *keep: decide nothing now. A listener callback, while the row needs item data or
// its folder and has no decision for its current name, leaves the row as it is: the sweep before every list paint
// decides it (a callback can come from a row of this thread's other tabs, which shows another folder).
// A sweep reuses a decision at most 50 ms old (it visits a row about twice); a callback reuses any for the same name.
static int ruleMatch(void* node,const char* source,bool* keep){
    *keep=false;
    if(!ready || (rules.empty() && !itemsInView))return -1;
    LARGE_INTEGER enter,leave;QueryPerformanceCounter(&enter);
    std::wstring name=rowName(node);
    int match=-1;
    bool needsView=itemsInView && !namesAsShown; // any row may be an item painted directly: only its path tells
    const bool dotted=name.find(L'.')!=std::wstring::npos;
    for(size_t i=0;!needsView && i<rules.size();++i){
        const GlobalRule& rule=rules[i];
        if(rule.none && !folderView)break; // no view: whether the folder is excluded cannot be told, so no rule for every folder paints
        if(!rule.folder.empty() && !folderView)continue; // no view: no folder, so a folder rule meets nothing
        if(namesAsShown){
            const int shown=shownMeets(rule,name);
            if(!shown)continue;
            if(shown<0)break; // only the item could tell: the row is not painted, and no later rule takes it
            needsView=rule.needsItem() || !rule.folder.empty() || !rule.excluded.empty();match=static_cast<int>(i);break;
        }
        const bool byItem=rule.needsFacts() || (dotted && !rule.words.empty());
        if(byItem?!mayMeet(rule,name):!wordsMeet(rule,name))continue;
        // a rule that leaves folders out needs the view's folder too: ruleFor decides it, also without a view
        needsView=byItem || rule.needsItem() || !rule.folder.empty() || !rule.excluded.empty();match=static_cast<int>(i);break;
    }
    QueryPerformanceCounter(&leave);++nameCalls;nameTicks+=leave.QuadPart-enter.QuadPart;
    if(!needsView)return match;
    const bool sweeping=!strcmp(source,"SWEEP") || !strcmp(source,"VIEW");
    const ULONGLONG now=GetTickCount64();
    auto known=itemVerdicts.find(node);
    if(known!=itemVerdicts.end() && known->second.name==name && (!sweeping || now-known->second.at<50))return known->second.rule;
    if(!sweeping){*keep=true;return -1;}
    // without a rule that needs the item here, the view's folder and the name decide
    int verdict;const unsigned gone=detached;
    {Deciding hold;verdict=itemsNeeded() && !namesAsShown?itemConditions(name):firstRule(name,nullptr);}
    // a row gone meanwhile (it may be this one) leaves no decision behind: a new row of that name may take its place
    if(verdict==-2 || detached!=gone){itemVerdicts.erase(node);return -1;}
    if(itemVerdicts.size()>4096)itemVerdicts.clear();
    itemVerdicts[node]={name,verdict,now};
    return verdict;
}
static thread_local bool styling;
// Rows are left as they are, neither painted nor cleared, their borders and text colours too, while what decides them is
// not whole: the rules and items after a read that failed or stopped for want of memory (until a read succeeds,
// recoverLater), the view's state after a connection that stopped once it had begun to take the new list's view (until
// a connection succeeds, colorRow), or the view's state when a self-check refused the connected list (it may show
// another folder now; until it connects again).
static thread_local bool rereading,viewUnsettled;
static bool holding(){return rereading || viewUnsettled || (listWindow && listWindow==skippedList);}
static bool fixtureView(){
    if(disabled || !IsWindow(frame) || GetWindowThreadProcessId(frame,nullptr)!=GetCurrentThreadId() || GetTickCount64()>=expires)return false;
    return true;
}
// Whether the row of the item at this path is left unpainted because the items this thread's connected view shows
// under its name (hidden extensions) were all read and disagree: the decision the row gets (itemConditions), told only
// where rows are decided now (as updateBound) and that view shows the item under that name. Else false, and the menu
// tells what the item meets on its own. Shell items pump messages: no row is decided meanwhile (styling, as while one
// is), and the view and the item's places are read from copies: a view connected meanwhile, or none, tells nothing.
// The index is not built again for the menu: one that does not tell (positions moved, or a name it lacks: an item of
// another view, or one shown since it was built) leaves the menu as before.
static bool namesakesDisagree(const std::wstring& path,const std::wstring& name){
    if(!ready || styling || holding() || !fixtureView() || !folderView || namesAsShown || !itemsNeeded())return false;
    const Flag held(styling);Deciding hold;
    const ComPtr<IFolderView2> view=folderView;
    if(itemConditions(name,false)!=-2 || !namesakesDiffer || folderView.Get()!=view.Get() || holding())return false;
    auto found=itemIndex.find(name);
    if(found==itemIndex.end())return false;
    const std::vector<int> places=found->second;
    for(int i:places){
        ComPtr<IShellItem> item;
        if(SUCCEEDED(view->GetItem(i,IID_PPV_ARGS(&item))) && sameText(itemPath(item.Get()),path))return true;
    }
    return false;
}
static thread_local void* container;
static void showState(void* row);
// Whether apps use the dark theme (Personalize AppsUseLightTheme 0; absent: light), which File Explorer follows
static bool darkTheme(){
    DWORD light=1,size=sizeof light;
    SHRegGetValueW(HKEY_CURRENT_USER,L"Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize",L"AppsUseLightTheme",SRRF_RT_REG_DWORD,nullptr,&light,&size);
    return !light;
}
// darkTheme() as read at attach, at each rule read and at a theme change (settingsChanged), not for every row
static thread_local bool darkNow;
static bool anyDark(){
    for(auto& r:rules)if(r.darkColor)return true;
    return std::any_of(items.begin(),items.end(),[](const DirectItem& i){return i.dark.color && !i.skip;});
}
// the colours of a rule (which >= 0) or of an item painted directly (-100 - its index) in the theme apps use now
static Paint paintOf(int which){
    if(which>=0){
        const GlobalRule& r=rules[which];
        return darkNow && r.darkColor?Paint{r.darkColor,r.darkText,r.darkEnd,r.vertical}:Paint{r.color,r.text,r.end,r.vertical};
    }
    const DirectItem& i=items[-100-which];
    return darkNow && i.dark.color?i.dark:i.paint;
}
static void updateBound(void* node,const char* source){
    if(styling || holding() || !fixtureView())return;
    void* type=nullptr;
    if(!readAt(node,0,&type,"row type") || type!=rowType)return;
    bool keep=false;int which;
    const HWND list=listWindow;const unsigned gone=detached;
    {const Flag held(styling);which=ruleMatch(node,source,&keep);}
    // a decision pumps messages (shell items): the list closed meanwhile (its rows gone), a row gone meanwhile (it may be
    // this one; the next sweep decides it again), or rows held since, leave the row as it is
    if(keep || listWindow!=list || detached!=gone || holding())return;
    const bool match=paints(which);
    const Paint want=!match?Paint{}:paintOf(which);
    auto painted=colored.find(node);
        const bool alreadyColored=painted!=colored.end();
    // a row painted for another rule, or for this rule before its colours changed, is painted again
    const bool samePaint=alreadyColored && match && painted->second==want;
    // the paint as the row's state shows it (shaded): a painted row whose colour was set for another state, or whose
    // last colour change failed, is painted again at once, whatever brought it here
    const int step=match?rowState(node):0;
    auto shown=shadeShown.find(node);
    const bool shadeBehind=samePaint && (shown==shadeShown.end() || shown->second!=step);
    static thread_local ULONGLONG recheckAt;
        const bool backgroundChanged=!strcmp(source,"BACKGROUND");
    const bool timed=backgroundChanged || !strcmp(source,"VIEW") || (!strcmp(source,"SWEEP") && GetTickCount64()>=recheckAt);
    const bool renew=samePaint && (shadeBehind || timed);
    if((match?samePaint:!alreadyColored) && !renew){
        // between renewals a sweep still checks the text colour: Explorer can change it after the last renewal
        if(match && !strcmp(source,"SWEEP")){const Flag held(styling);repairText(node);}
        return;
    }
    // a change for the state alone (or its retry after a failure) leaves the renewal time and the text colour as they were
    const bool stateOnly=samePaint && !timed;
    if(match && !stateOnly)recheckAt=GetTickCount64()+150;
    Flag held(styling);
    if(match && !alreadyColored)trace("color-start",listWindow);HRESULT hr=match?applyPaint(node,want,step):clearColor(node,background());
    if(SUCCEEDED(hr) && !stateOnly && textUsable())setText(node,want.text); // 0 only clears a row this helper gave a text colour
    if(match && SUCCEEDED(hr))shadeShown[node]=step;else shadeShown.erase(node); // after a failure the state shown is not known
    if(SUCCEEDED(hr)){
        if(match){if(!alreadyColored)trace("color-applied",listWindow);colored[node]=want;}else colored.erase(node);
        char msg[112];sprintf_s(msg,"FT %s %s row=%p\n",source,match?"SET":"CLEAR",node);
        if(!renew)OutputDebugStringA(msg);
    }
    held.done();
    if(SUCCEEDED(hr))showState(node); // the border follows the paint: on with it, off without it
}
// The border a painted row's state asks for: 2 px while it is selected, 1 px while the mouse is over it, none otherwise
// and on rows this helper did not paint (File Explorer's own colours show there). Blue as File Explorer's selection:
// #0078D4 in the light theme, #60CDFF in the dark one (the apps' theme, which File Explorer follows). The paint goes
// deeper by the same step (shaded), in updateBound, which the same state change reaches first.
static DWORD stateColour(){
    return 0xff000000u|(darkTheme()?RGB(0x60,0xCD,0xFF):RGB(0x00,0x78,0xD4));
}
// a row's padding or margin as DirectUI has it now
static bool readBox(const RECT* (*get)(void*,void**),void* row,RECT* box){
    void* value=nullptr;
    const RECT* now=get(row,&value);
    const bool read=now && readRaw(now,box,sizeof *box);
    if(value)releaseValue(value);
    return read;
}
// Before this helper first changes a row's padding or margin: whether File Explorer set the row's value itself. Removing
// the row's own value changes what the row has when File Explorer had set one; that value is then set again at once.
static HRESULT learnBox(void* row,const void* prop,const RECT* (*get)(void*,void**),HRESULT (*set)(void*,int,int,int,int),Box* box){
    HRESULT hr=clearColor(row,prop);
    if(FAILED(hr))return hr; // nothing changed
    box->changed=true;
    RECT now;
    if(!readBox(get,row,&now) || !EqualRect(&now,&box->was)){ // not read again: taken as File Explorer's own, kept as it was
        box->local=true;
        hr=set(row,box->was.left,box->was.top,box->was.right,box->was.bottom);
    }
    return hr;
}
// gives a row back the padding or margin it had: File Explorer's own value set again, or this helper's removed (the
// style's value then shows, as the style has it now)
static HRESULT restoreBox(void* row,const void* prop,HRESULT (*set)(void*,int,int,int,int),const Box& box){
    return box.local?set(row,box.was.left,box.was.top,box.was.right,box.was.bottom):clearColor(row,prop);
}
static void showState(void* row){
    if(!stateUsable() || styling || holding() || !fixtureView())return;
    const int want=!colored.count(row)?0:rowState(row);
    auto had=ringed.find(row);
    if(want==(had==ringed.end()?0:had->second.width))return;
    Ring ring=had!=ringed.end()?had->second:Ring{};
    Flag held(styling);
    HRESULT hr=S_OK;
    if(want){
        // a padding or margin this helper has not changed is read as the row has it now; nothing is changed when it
        // cannot be read
        if((!ring.padding.changed && !readBox(paddingOf,row,&ring.padding.was)) || (!ring.margin.changed && !readBox(marginOf,row,&ring.margin.was)))hr=E_FAIL;
        else{
            // The border takes its room from the padding, then from the margin, side by side: the row keeps its size and
            // place and its contents stay where they were, as with File Explorer's own border on a selected row.
            const RECT& pw=ring.padding.was;const RECT& mw=ring.margin.was;
            const LONG pad[4]={pw.left,pw.top,pw.right,pw.bottom},mar[4]={mw.left,mw.top,mw.right,mw.bottom};
            int p[4],m[4];bool padding=false,margin=false;
            for(int i=0;i<4;++i){
                const int fromPadding=(std::min)((int)pad[i],want);
                p[i]=pad[i]-fromPadding;m[i]=mar[i]-(std::min)((int)mar[i],want-fromPadding);
                padding|=p[i]!=pad[i];margin|=m[i]!=mar[i];
            }
            hr=applyBorder(row,want,want,want,want);
            if(SUCCEEDED(hr))hr=applyBorderColor(row,stateColour());
            if(SUCCEEDED(hr) && (padding || ring.padding.changed)){
                if(!ring.padding.changed)hr=learnBox(row,paddingProp(),paddingOf,applyPadding,&ring.padding);
                if(SUCCEEDED(hr))hr=applyPadding(row,p[0],p[1],p[2],p[3]);
            }
            if(SUCCEEDED(hr) && (margin || ring.margin.changed)){
                if(!ring.margin.changed)hr=learnBox(row,marginProp(),marginOf,applyMargin,&ring.margin);
                if(SUCCEEDED(hr))hr=applyMargin(row,m[0],m[1],m[2],m[3]);
            }
            // kept after a failure too: the border and the room taken go when the state does
            ring.width=SUCCEEDED(hr)?want:-1;ringed[row]=ring;
            static thread_local bool toldRoom;
            if(!toldRoom){
                toldRoom=true;
                logtext("row state: row padding %ld,%ld,%ld,%ld (%s) margin %ld,%ld,%ld,%ld; a %d px border leaves padding %d,%d,%d,%d margin %d,%d,%d,%d",
                    pad[0],pad[1],pad[2],pad[3],!ring.padding.changed?"not changed":ring.padding.local?"File Explorer's own":"the style's",
                    mar[0],mar[1],mar[2],mar[3],want,p[0],p[1],p[2],p[3],m[0],m[1],m[2],m[3]);
            }
        }
    }else{
        // every part is given back even when one fails; what failed is tried again at the next state change, and what
        // was given back is read afresh before it is changed again
        HRESULT step=clearColor(row,borderProp());hr=step;
        step=clearColor(row,borderColorProp());if(FAILED(step))hr=step;
        if(ring.padding.changed){step=restoreBox(row,paddingProp(),applyPadding,ring.padding);if(FAILED(step))hr=step;else ring.padding=Box{};}
        if(ring.margin.changed){step=restoreBox(row,marginProp(),applyMargin,ring.margin);if(FAILED(step))hr=step;else ring.margin=Box{};}
        if(SUCCEEDED(hr))ringed.erase(row);else{ring.width=-1;ringed[row]=ring;}
    }
    held.done();
    static thread_local int told,failed;
    const char* state=want==2?"selected":want?"mouse over":"neither";
    if(told<8){++told;logtext("row state: %s, border %d px on row %p (hr 0x%08lx)",state,want,row,hr);}
    else if(FAILED(hr) && failed<8){++failed;logtext("row state: %s, border %d px on row %p failed (hr 0x%08lx)",state,want,row,hr);}
}
static const void* childrenProperty;
static void observeChildren(void*);
// DirectUI::IElementListener, in the slot order check 4 confirms on every connection.
struct ElementListener {
#ifdef GUARD_TEST_LISTENER_ORDER
    virtual void detach(void* node)=0; // guard test: the first two slots swapped
    virtual void attach(void* node)=0;
#else
    virtual void attach(void* node)=0;
    virtual void detach(void* node)=0;
#endif
    virtual bool changing(void* node,const void* prop,int index,void* old,void* next)=0;
    virtual void changed(void* node,const void* prop,int index,void* old,void* next)=0;
    virtual void input(void* node,void* event)=0;
    virtual void event(void* node,void* event)=0;
};
class RowListener final:public ElementListener {
public:
    // DirectUI calls attach inside addListener: no exception goes back through it. A row not noted for want of memory
    // is listened to again by the next sweep, so it hears each change twice (deciding it the same); only a noted row
    // counts in locks, and its detach takes it off.
    void attach(void* node)override{
        bool noted=false;
        try{noted=watched.insert(node).second;}catch(...){}
        if(noted)InterlockedIncrement(&locks);
    }
    void detach(void* node)override{
        ++detached;
        colored.erase(node);shadeShown.erase(node);textColored.erase(node);itemVerdicts.erase(node);ringed.erase(node);
        if(watched.erase(node))InterlockedDecrement(&locks);
        if(node==container){container=nullptr;reconnectPending=true;logtext("list container went away: reconnect at next paint");}
    }
    bool changing(void* node,const void* prop,int,void*,void* next)override{
        if(node==container && prop==childrenProperty && next)observeChildren(valueChildren(next));
        else if(node!=container)updateBound(node,"CHANGING");
        return true;
    }
    void changed(void* node,const void* prop,int,void*,void* next)override{
        if(node==container && prop==childrenProperty && next)observeChildren(valueChildren(next));
        else if(node!=container){
            updateBound(node,prop==background()?"BACKGROUND":"PROPERTY");
            if(stateUsable() && (prop==selectedProp() || prop==mouseWithinProp()))showState(node);
        }
    }
    void input(void*,void*)override{}
    void event(void*,void*)override{}
};
static RowListener listener;
// Records what DirectUI calls on a listener without touching the arguments, so a changed interface cannot hurt.
class ProbeListener final:public ElementListener {
public:
    struct Call {char kind;void* node;const void* prop;};
    static const int room=32;
    Call calls[room];
    int count=0;
    void note(char kind,void* node,const void* prop){if(count<room)calls[count]={kind,node,prop};++count;}
    void attach(void* node)override{note('a',node,nullptr);}
    void detach(void* node)override{note('d',node,nullptr);}
    bool changing(void* node,const void* prop,int,void*,void*)override{note('g',node,prop);return true;}
    void changed(void* node,const void* prop,int,void*,void*)override{note('c',node,prop);}
    void input(void* node,void*)override{note('i',node,nullptr);}
    void event(void* node,void*)override{note('e',node,nullptr);}
};
static thread_local ProbeListener probe;
// DirectUI's DynamicArray<Element*>: a count with flags, then up to two elements inline or a heap pointer.
struct ElementList {
    unsigned flags;
    union {void** heap;void* inlineNodes[2];};
};
static bool childRows(void* array,void* type,std::vector<void*>& rows){
    unsigned flags=0;
    if(!array || !readAt(array,offsetof(ElementList,flags),&flags,"children list"))return false;
    unsigned count=flags&0xfffffff;
    bool heap=(flags&0x10000000)!=0;
    if(count>512||(!heap && count>2))return false;
    void** nodes=reinterpret_cast<void**>(static_cast<char*>(array)+offsetof(ElementList,inlineNodes));
    if(heap && !readAt(array,offsetof(ElementList,heap),&nodes,"children list"))return false;
    for(unsigned i=0;i<count;++i){
        void *row=nullptr,*kind=nullptr;
        if(!readAt(nodes,i*sizeof(void*),&row,"children list"))return false;
        if(!row)continue;
        if(!readAt(row,0,&kind,"children list"))return false;
        if(kind==type)rows.push_back(row);
    }
    return true;
}
// Text colour (rules.ini TextColor). A row's own foreground does not reach its text, so it goes on the
// row and on every element up to three levels below it, at most 64 (details view: 3 children holding the 4 column cells).
// Child lists are read through readAt like every other read of Explorer's memory. A row is cleared
// again only if this helper gave it a text colour, so a value Explorer set itself is never removed.
static void descendants(void* node,int depth,std::vector<std::pair<void*,int>>& out){
    if(depth>3 || out.size()>=64 || disabled)return;
    void* keeper=nullptr;
    void* array=getChildren(node,&keeper);
    unsigned flags=0;
    if(array && readAt(array,offsetof(ElementList,flags),&flags,"text colour children")){
        unsigned count=flags&0xfffffff;
        bool heap=(flags&0x10000000)!=0;
        void** nodes=reinterpret_cast<void**>(static_cast<char*>(array)+offsetof(ElementList,inlineNodes));
        if(count<=64 && (heap || count<=2) && (!heap || readAt(array,offsetof(ElementList,heap),&nodes,"text colour children"))){
            for(unsigned i=0;i<count && out.size()<64;++i){
                void* child=nullptr;
                if(!readAt(nodes,i*sizeof(void*),&child,"text colour children"))break;
                if(child){out.push_back({child,depth});descendants(child,depth+1,out);}
            }
        }
    }
    if(keeper)releaseValue(keeper);
}
static void textElements(void* row,std::vector<std::pair<void*,int>>& all){all.assign(1,{row,0});descendants(row,1,all);}
// Read-back check, once per process right after the first text colour is set: GetForegroundColor on that row gives
// DirectUI's Fill (a type byte, then the colour in a union; in the tests not at offset 4). The colour just set
// must be found at offset 4, 8 or 12 of its first 16 bytes (a Fill is at least that long), as given or with red and
// blue swapped; that offset, form and type byte are then what repairText compares. Not found: no repair.
static volatile LONG textCheck; // 0 not tried, 1 confirmed, -1 refused
static BYTE solidType;
static int colourOffset=4;
static bool swappedForm;
static DWORD swapRB(DWORD c){return (c&0xff00ff00u)|((c&0xffu)<<16)|((c>>16)&0xffu);}
static bool readForeground(void* node,BYTE* type,DWORD* colour){
    void* value=nullptr;
    const void* fill=foregroundOf(node,&value);
    bool ok=fill && readAt(fill,0,type,"text colour read-back") && readAt(fill,colourOffset,colour,"text colour read-back");
    if(value)releaseValue(value);
    return ok;
}
static void checkReadBack(void* row,DWORD text){
    if(textCheck || !foregroundOf)return;
    void* value=nullptr;
    const void* fill=foregroundOf(row,&value);
    BYTE bytes[16]{};
    bool read=fill && readRaw(fill,bytes,sizeof bytes); // a probe: a failed read only turns the repair off
    if(value)releaseValue(value);
    int at=0;bool swapped=false;
    for(int k=4;read && !at && k<=12;k+=4){
        DWORD d;memcpy(&d,bytes+k,sizeof d);
        if(d==text)at=k;else if(d==swapRB(text)){at=k;swapped=true;}
    }
    if(at){solidType=bytes[0];colourOffset=at;swappedForm=swapped;}
    if(InterlockedCompareExchange(&textCheck,at?1:-1,0))return;
    char dump[64]="";
    for(int k=0;read && k<16;++k)sprintf_s(dump+k*3,sizeof dump-k*3,"%02x ",bytes[k]);
    if(at)logtext("text colour read-back: ok (type %u, colour at +%d%s; fill %s)",bytes[0],at,swapped?", red and blue swapped":"",dump);
    else logtext("text colour read-back: %08lx not found (fill %s): no repair",text,read?dump:"unreadable");
}
static thread_local std::set<void*> textNodes; // diagnosis: elements this helper set, to tell a changed value from a new element
// text: the colour to set, or 0 to clear
static void setText(void* row,DWORD text){
    const bool on=text!=0;
    if(!on && !textColored.count(row))return;
    std::vector<std::pair<void*,int>> all;textElements(row,all);
    if(disabled)return;
    static thread_local bool described; // once per window: which elements a coloured row holds
    if(on && !described){
        described=true;
        int perDepth[4]={};std::string names;
        for(auto& e:all){
            ++perDepth[e.second];
            void* value=nullptr;const wchar_t* text=accessibleName(e.first,&value);
            if(text && *text){names+=" d";names+=char('0'+e.second);names+="=\"";names+=utf8(text);names+='"';}
            if(value)releaseValue(value);
        }
        logtext("row descendants: depth1=%d depth2=%d depth3=%d names:%s",perDepth[1],perDepth[2],perDepth[3],names.c_str());
    }
    int refused=0;
    for(auto& e:all){
        if(FAILED(on?applyForeground(e.first,text):clearColor(e.first,foregroundProp())))++refused;
        if(on)textNodes.insert(e.first);else textNodes.erase(e.first);
    }
    if(textNodes.size()>4096)textNodes.clear();
    static thread_local int logged;
    if(refused && logged++<3)logtext("text colour: %d of %zu elements refused",refused,all.size());
    if(on){textColored[row]=text;checkReadBack(row,text);}else textColored.erase(row);
}
// Explorer can change a coloured row's text after the last renewal: a live theme switch, and scrolling a long list,
// give the row new column cells in the theme's colour. Between renewals the
// coloured rows' text elements are read and the colour set again where it differs. A new element is ordinary; the same
// element changed back more than 3 times in 2 s means Explorer keeps undoing it, so that element is left alone. At most
// 100 repairs a second, as a limit on cost.
struct RepairNote {ULONGLONG since=0;int count=0;};
static thread_local std::map<void*,RepairNote> repairNotes;
static thread_local ULONGLONG repairSecond;
static thread_local int repairsThisSecond,repairsLogged,fightsLogged;
static void repairText(void* row){
    auto given=textColored.find(row);
    if(textCheck!=1 || !textUsable() || given==textColored.end())return;
    const DWORD text=given->second;
    std::vector<std::pair<void*,int>> all;textElements(row,all);
    if(disabled)return;
    for(auto& e:all){
        BYTE type=0xff;DWORD colour=0;
        if(!readForeground(e.first,&type,&colour)){if(disabled)return;continue;}
        if(type==solidType && colour==(swappedForm?swapRB(text):text))continue;
        ULONGLONG now=GetTickCount64();
        if(now-repairSecond>1000){repairSecond=now;repairsThisSecond=0;}
        if(repairsThisSecond>=100)return;
        if(repairNotes.size()>1024)repairNotes.clear();
        RepairNote& note=repairNotes[e.first];
        if(now-note.since>2000){note.since=now;note.count=0;}
        if(++note.count>3){
            if(note.count==4 && fightsLogged++<4)logtext("text colour: element %p of row %p keeps changing back, left alone",e.first,row);
            continue;
        }
        ++repairsThisSecond;
        if(repairsLogged++<8)logtext("text colour repaired: row %p, element at depth %d (%s) had type %u colour %08lx",
                                     row,e.second,textNodes.count(e.first)?"set before":"new element",type,colour);
        trace("text-repair",listWindow,e.second);
        setText(row,text);
        return;
    }
}
// In the tests, after a live theme switch the text was back in the theme's colours although this helper set it
// again at the list paint about 0.27 s after reconnecting; the last two paints followed within 0.04 s and nothing after
// them. So the coloured rows are also checked after each list paint and 0.7 s and 1.5 s after each connection.
// Only rows still watched are touched: a destroyed row leaves both sets through its listener's detach.
static void repairAll(){
    if(styling || holding() || textCheck!=1 || textColored.empty() || !fixtureView())return;
    std::vector<void*> rows;
    for(auto& given:textColored)if(watched.count(given.first))rows.push_back(given.first);
    const Flag held(styling);
    for(void* row:rows){if(disabled)break;repairText(row);}
}
static void CALLBACK repairLater(HWND,UINT,UINT_PTR id,DWORD){KillTimer(nullptr,id);repairAll();}
static void observeChildren(void* array){
    std::vector<void*> rows;
    if(!fixtureView() || !childRows(array,rowType,rows))return;
    for(void* row:rows){
        if(!watched.count(row))addListener(row,&listener);
        updateBound(row,"CHILDREN");
    }
}
// diagnosis: what sweeps cost over a window's lifetime, and how many rows the container pass decides
static thread_local LONGLONG sweepCalls,sweepTicks,sweepMaxTicks,sweepsOver8,sweepsOver16,containerPasses,containerRows,containerMaxRows,containerTooLong; // TooLong: childRows refused the list
static void sweepRows(const char* source){
    if(!fixtureView() || !hostNode || !IsWindow(hostWindow) || !IsWindow(listWindow))return;
#ifdef GUARD_TEST_LATE_FAULT
    // guard test: once the test creates the flag file, the next sweep reads a bad address, so the helper turns off
    // while rows are already painted
    if(!logFolder().empty() && GetFileAttributesW((logFolder()+L"\\fault.flag").c_str())!=INVALID_FILE_ATTRIBUTES){
        void* fault=nullptr;
        if(!readAt(reinterpret_cast<void*>(0x10),0,&fault,"sweep (guard test read after painting)"))return;
    }
#endif
    RECT r;GetWindowRect(listWindow,&r);
    // a row's decision pumps messages (shell items): the list closed meanwhile ends the sweep, its rows gone
    const HWND list=listWindow;
    for(int y=r.top+5;y<r.bottom && listWindow==list;y+=12){
        POINT p={r.left+68,y};ScreenToClient(hostWindow,&p);
        void* node=hitNode(hostNode,&p);
        for(int i=0;node && i<16;++i,node=parentNode(node)){
            void* type=nullptr;
            if(!readAt(node,0,&type,"sweep (element type)"))return;
            if(type!=rowType)continue;
            if(!watched.count(node))addListener(node,&listener);
            updateBound(node,source);break;
        }
    }
    // A rule that needs item data or a folder is decided only here (listener callbacks keep the row as it is), and the
    // line above crosses only the first column of an icon, tile or multi-column list view (without this, only the
    // top-left item was painted). Outside details view, every row in the connected container is decided too.
    if(viewDependent() && folderView && container && !disabled){
        FOLDERVIEWMODE mode=FVM_AUTO;
        if(SUCCEEDED(folderView->GetCurrentViewMode(reinterpret_cast<UINT*>(&mode))) && mode!=FVM_DETAILS){
            void* keeper=nullptr;std::vector<void*> rows;
            bool listed=false;
            try{listed=childRows(getChildren(container,&keeper),rowType,rows);}catch(...){if(keeper)releaseValue(keeper);throw;}
            if(keeper)releaseValue(keeper);
            if(!listed)++containerTooLong;else{++containerPasses;containerRows+=rows.size();if(static_cast<LONGLONG>(rows.size())>containerMaxRows)containerMaxRows=rows.size();}
            // every row is listened to before any is decided, so a row gone meanwhile shows in detached: the rest wait for
            // the next sweep
            for(void* row:rows)if(listed && !disabled && !watched.count(row))addListener(row,&listener);
            const unsigned gone=detached;
            for(void* row:rows){
                if(!listed || disabled || listWindow!=list || detached!=gone)break;
                updateBound(row,source);
            }
        }
    }
}
static void sweep(const char* source="SWEEP"){
    LARGE_INTEGER enter,leave;QueryPerformanceCounter(&enter);
    sweepRows(source);
    QueryPerformanceCounter(&leave);++sweepCalls;LONGLONG t=leave.QuadPart-enter.QuadPart;sweepTicks+=t;if(t>sweepMaxTicks)sweepMaxTicks=t;
    static thread_local LONGLONG frequency;if(!frequency){LARGE_INTEGER f;QueryPerformanceFrequency(&f);frequency=f.QuadPart;}
    if(t*1000>8*frequency)++sweepsOver8;if(t*1000>16*frequency)++sweepsOver16;
}

// check names: the name painting relies on (the row element's accessible name) is the file name UI Automation
// shows in that row, for up to two visible rows of different files.
static bool checkName(IUIAutomationElement* row,void* node,std::wstring* nameOut,char* why,size_t room){
#ifdef GUARD_TEST_FAULT
    void* fault=nullptr;
    if(!readAt(reinterpret_cast<void*>(0x10),0,&fault,"check names (guard test read)"))return false;
#endif
    std::wstring element=rowName(node); // first: UI Automation pumps messages, and the row may be gone after its call
    *nameOut=element; // also when the check fails: the caller tells whether the row was renamed meanwhile
    BSTR shown=nullptr;
    if(FAILED(row->get_CurrentName(&shown)) || !shown){sprintf_s(why,room,"UI Automation gave no row name");return false;}
    bool same=!element.empty() && element==shown;
    if(!same)_snprintf_s(why,room,_TRUNCATE,"element name \"%s\", UIA \"%s\"",utf8(element.c_str()).c_str(),utf8(shown).c_str());
    else _snprintf_s(why,room,_TRUNCATE,"\"%s\"",utf8(shown).c_str());
    SysFreeString(shown);
    return same;
}
// check 4: a recording listener on one row, then one background change and its undo, must hear exactly what
// RowListener relies on: attach(row); for the change changing(row, Background) first, then changed(row, Background);
// for the undo changed(row, Background) (measured on 26100: RemoveLocalValue sends no changing); detach(row).
static bool sawChange(const ProbeListener& p,int from,int to,void* node,const void* prop,bool changingFirst){
    if(to<=from || (changingFirst && (p.calls[from].kind!='g' || p.calls[from].prop!=prop)))return false;
    bool changed=false;
    for(int i=from;i<to;++i){
        auto& c=p.calls[i];
        if(c.node!=node || (c.kind!='g' && c.kind!='c') || (c.kind=='g' && changed))return false;
        if(c.kind=='c' && c.prop==prop)changed=true;
    }
    return changed;
}
static bool calibrate(void* node,char* why,size_t room){
    const void* bg=background();
    probe.count=0;
    HRESULT added=addListener(node,&probe);
    int afterAdd=probe.count;
    Flag held(styling); // after a tab switch the real listener may already watch this row: keep it out of the experiment
    auto painted=colored.find(node);
    const DWORD base=painted!=colored.end()?painted->second.color:rules.empty()?hexColour(L"#FFDB6E"):rules.front().color;
    HRESULT set=SUCCEEDED(added)?applyColor(node,base^0x00010101):E_FAIL;
    int afterSet=probe.count;
    // undone to the colour the row showed (its shade as last set): while rows are left as they are (holding) the row
    // keeps it, and a state change since is shaded by the connection's sweep
    auto step=shadeShown.find(node);
    auto shown=colored.find(node);
    const Paint was=shown!=colored.end()?shown->second:Paint{}; // a copy: the row's entry may go while it is painted
    HRESULT undo=SUCCEEDED(set)?(shown!=colored.end()?applyPaint(node,was,step!=shadeShown.end()?step->second:rowState(node)):clearColor(node,bg)):E_FAIL;
    int afterUndo=probe.count;
    if(SUCCEEDED(added))removeListener(node,&probe);
    held.done();
    int total=probe.count;
    // e.g. "attach / changing changed / changed changed / detach"; "?" marks a call about another element or property
    std::string heard;
    for(int i=0;i<total && i<ProbeListener::room;++i){
        static const char* names[]={"attach","detach","changing","changed","input","event"};
        const char* kinds="adgcie";
        auto& c=probe.calls[i];
        if(i==afterAdd || i==afterSet || i==afterUndo)heard+=" /";
        heard+=(heard.empty()?"":" ");heard+=names[strchr(kinds,c.kind)-kinds];
        if(c.node!=node || ((c.kind=='g' || c.kind=='c') && c.prop!=bg))heard+='?';
    }
    bool ok=SUCCEEDED(added) && SUCCEEDED(set) && SUCCEEDED(undo) && total<=ProbeListener::room &&
        afterAdd==1 && probe.calls[0].kind=='a' && probe.calls[0].node==node &&
        sawChange(probe,afterAdd,afterSet,node,bg,true) && sawChange(probe,afterSet,afterUndo,node,bg,false) &&
        total==afterUndo+1 && probe.calls[afterUndo].kind=='d' && probe.calls[afterUndo].node==node;
    if(ok)sprintf_s(why,room,"heard %s",heard.c_str());
    else sprintf_s(why,room,"heard %s; expected attach / changing then changed / changed / detach (add 0x%08lx set 0x%08lx undo 0x%08lx)",
                   heard.empty()?"nothing":heard.c_str(),added,set,undo);
    return ok;
}
// UI Automation's runtime id for a DirectUI row carries the row element's address; walk up from the hit element to it.
static void* elementOf(IUIAutomationElement* row,DWORD pid,void* host,HWND base){
    RECT r;SAFEARRAY* ids=nullptr;
    if(FAILED(row->get_CurrentBoundingRectangle(&r)) || FAILED(row->GetRuntimeId(&ids)) || !ids)return nullptr;
    LONG a=0,b=-1;SafeArrayGetLBound(ids,1,&a);SafeArrayGetUBound(ids,1,&b);
    int parts[3]={};
    if(b-a==2)for(LONG i=a;i<=b;++i)SafeArrayGetElement(ids,&i,&parts[i-a]);
    SafeArrayDestroy(ids);
    if(parts[0]!=static_cast<int>(pid))return nullptr;
    if(!IsWindow(base))return nullptr; // UI Automation pumped messages: the host is gone with its window
    auto id=static_cast<uintptr_t>(static_cast<unsigned>(parts[1])) |
        (static_cast<uintptr_t>(static_cast<unsigned>(parts[2]))<<32);
    POINT screen={r.left+48,(r.top+r.bottom)/2},client=screen;ScreenToClient(base,&client);
    for(POINT point:{client,screen}){
        void* node=hitNode(host,&point);
        for(int depth=0;node && depth<16;++depth,node=parentNode(node))
            if(reinterpret_cast<uintptr_t>(node)==id)return node;
    }
    return nullptr;
}
// A list window's own DirectUI host, read from that window's data instead of keyboard focus: clicking a folder in the
// navigation pane's tree leaves focus in the tree, outside DirectUI, so the focused host is null when the new list
// window first shows. Which slot holds the host is a guess about Explorer's private data, so a slot that fails a test
// is only ruled out (it does not turn this helper off). A slot counts when it points at committed readable memory whose
// first word is a vtable in a loaded image's read-only data, and dui70's HWNDElement::GetHWND on it names this list.
static bool readable(const void* address,size_t size){
    MEMORY_BASIC_INFORMATION m{};
    if(!VirtualQuery(address,&m,sizeof m) || m.State!=MEM_COMMIT || (m.Protect&(PAGE_GUARD|PAGE_NOACCESS)))return false;
    if(!(m.Protect&(PAGE_READONLY|PAGE_READWRITE|PAGE_WRITECOPY|PAGE_EXECUTE_READ|PAGE_EXECUTE_READWRITE|PAGE_EXECUTE_WRITECOPY)))return false;
    return static_cast<const char*>(address)+size<=static_cast<const char*>(m.BaseAddress)+m.RegionSize;
}
static bool readOnlyImage(const void* address){
    MEMORY_BASIC_INFORMATION m{};
    return VirtualQuery(address,&m,sizeof m) && m.State==MEM_COMMIT && m.Type==MEM_IMAGE && (m.Protect&0xff)==PAGE_READONLY;
}
static bool windowOfHost(void* host,HWND* out){
    __try{*out=hostWindowOf(host);return true;}
    __except(GetExceptionCode()==EXCEPTION_ACCESS_VIOLATION?EXCEPTION_EXECUTE_HANDLER:EXCEPTION_CONTINUE_SEARCH){return false;}
}
static void* listHost(HWND list,const char** from){
    const LONG_PTR extra=GetClassLongPtrW(list,GCL_CBWNDEXTRA);
    const struct {const char* name;LONG_PTR value;} slots[]={
        {"userdata",GetWindowLongPtrW(list,GWLP_USERDATA)},
        {"extra0",extra>=static_cast<LONG_PTR>(sizeof(void*))?GetWindowLongPtrW(list,0):0},
    };
    char why[2][96]{};int n=0;
    for(auto& s:slots){
        void* p=reinterpret_cast<void*>(s.value);void* vtable=nullptr;HWND w=nullptr;
        const char* no=!p?"empty":(!readable(p,sizeof vtable) || !readRaw(p,&vtable,sizeof vtable))?"unreadable":
            !readOnlyImage(vtable)?"no image vtable":!windowOfHost(p,&w)?"GetHWND faulted":w!=list?"other window":nullptr;
        if(!no){*from=s.name;return p;}
        sprintf_s(why[n++],"%s %p %s",s.name,p,no);
    }
    static thread_local HWND noted; // once per list window: the connection is tried again on later events
    if(noted!=list){noted=list;logtext("window data: no host (%s, %s; %lld extra bytes)",why[0],why[1],static_cast<long long>(extra));}
    return nullptr;
}
// check view: among this thread's tabs, the active shell view whose window is the list's parent (SHELLDLL_DefView).
static bool findView(HWND list,char* why,size_t room){
    folderView.Reset();
    HWND parent=GetParent(list);
    for(size_t tab=1;;++tab){
        ComPtr<IShellBrowser> browser=tabAt(tab-1);if(!browser)break;
        ComPtr<IShellView> view;HWND window=nullptr;
        if(FAILED(browser->QueryActiveShellView(&view)) || !view || FAILED(view->GetWindow(&window)) || window!=parent)continue;
        if(FAILED(view.As(&folderView))){sprintf_s(why,room,"tab %zu's view has no IFolderView2",tab);return false;}
        sprintf_s(why,room,"tab %zu of %zu",tab,tabCount());
        return true;
    }
    sprintf_s(why,room,"no active shell view among %zu tabs has window %p",tabCount(),parent);
    return false;
}
static std::wstring plain(const wchar_t* text){ // shown text without direction marks, no-break spaces as spaces, trimmed
    std::wstring out;
    for(const wchar_t* p=text;p && *p;++p){
        wchar_t c=*p;
        if(c==0x200E || c==0x200F || (c>=0x202A && c<=0x202E) || (c>=0x2066 && c<=0x2069))continue;
        out+=(c==0x00A0 || c==0x202F)?L' ':c;
    }
    size_t a=out.find_first_not_of(L' '),b=out.find_last_not_of(L' ');
    return a==std::wstring::npos?L"":out.substr(a,b-a+1);
}
static std::wstring detailText(IShellFolder2* folder,PCUITEMID_CHILD child,UINT column){
    SHELLDETAILS d{};wchar_t text[260]{};
    if(FAILED(folder->GetDetailsOf(child,column,&d)) || FAILED(StrRetToBufW(&d.str,child,text,ARRAYSIZE(text))))return L"";
    return plain(text);
}
// The size as the details view shows it, always in KB ("1KB"). GetDetailsOf formats it otherwise ("1.00KB").
// A folder has no size: empty, like its cell.
static std::wstring sizeText(IFolderView2* view,int position){
    ComPtr<IShellItem2> item;PROPVARIANT v;PropVariantInit(&v);PWSTR text=nullptr;std::wstring out;
    if(SUCCEEDED(view->GetItem(position,IID_PPV_ARGS(&item))) && SUCCEEDED(item->GetProperty(sizeKey,&v)) && v.vt!=VT_EMPTY &&
       SUCCEEDED(PSFormatForDisplayAlloc(sizeKey,v,PDFF_ALWAYSKB,&text)) && text)out=plain(text);
    if(text)CoTaskMemFree(text);
    PropVariantClear(&v);
    return out;
}
// check details, on the visible rows check names used: the index holds the row's name, the item at each of those view
// positions really has that name (IShellFolder::GetDisplayNameOf), and where the row shows a "date modified" or "size"
// cell (details view with those columns), the cell's text is what the folder gives for that item in that column.
static bool checkDetails(IUIAutomation* u,IUIAutomationElement* row,const std::wstring& name,std::string& seen,char* why,size_t room){
    // UI Automation and shell items pump messages: the list connected before, closed meanwhile, releases the view and
    // clears the index (listPaint), so both are read from copies here
    const ComPtr<IFolderView2> view=folderView;
    auto found=itemIndex.find(name);
    if(!view || found==itemIndex.end()){_snprintf_s(why,room,_TRUNCATE,"\"%s\" is not among the view's %d items",utf8(name.c_str()).c_str(),indexedCount);return false;}
    const std::vector<int> places=found->second;
    ComPtr<IShellFolder2> folder;
    if(FAILED(view->GetFolder(IID_PPV_ARGS(&folder)))){sprintf_s(why,room,"the view has no IShellFolder2");return false;}
    int columns[2]={-1,-1};std::wstring titles[2]; // 0 date modified, 1 size
    for(UINT c=0;c<256 && (columns[0]<0 || columns[1]<0);++c){
        SHCOLUMNID id{};
        if(FAILED(folder->MapColumnToSCID(c,&id)))break;
        int k=sameKey(id,modifiedKey)?0:sameKey(id,sizeKey)?1:-1;
        if(k>=0 && columns[k]<0){columns[k]=static_cast<int>(c);titles[k]=detailText(folder.Get(),nullptr,c);}
    }
    bool has[2]={};std::wstring shown[2];std::string cells;
    ComPtr<IUIAutomationCondition> all;ComPtr<IUIAutomationElementArray> list;int n=0;
    if(SUCCEEDED(u->CreateTrueCondition(&all)) && SUCCEEDED(row->FindAll(TreeScope_Children,all.Get(),&list)) && list)list->get_Length(&n);
    for(int i=0;i<n;++i){
        ComPtr<IUIAutomationElement> cell;BSTR label=nullptr;VARIANT value;VariantInit(&value);
        if(FAILED(list->GetElement(i,&cell)) || !cell)continue;
        cell->get_CurrentName(&label);
        std::wstring title=plain(label),text;
        if(SUCCEEDED(cell->GetCurrentPropertyValue(UIA_ValueValuePropertyId,&value)) && value.vt==VT_BSTR)text=plain(value.bstrVal);
        VariantClear(&value);
        if(text.empty() && SUCCEEDED(cell->GetCurrentPropertyValue(UIA_LegacyIAccessibleValuePropertyId,&value)) && value.vt==VT_BSTR)text=plain(value.bstrVal);
        VariantClear(&value);SysFreeString(label);
        cells+=" ["+utf8(title.c_str())+"="+utf8(text.c_str())+"]";
        for(int k=0;k<2;++k)if(columns[k]>=0 && !has[k] && !title.empty() && title==titles[k]){has[k]=true;shown[k]=text;}
    }
    static thread_local bool described; // once per window: what a row's cells look like
    if(!described){described=true;logtext("row cells:%s; columns: date %d \"%s\", size %d \"%s\"",cells.empty()?" none":cells.c_str(),
                                         columns[0],utf8(titles[0].c_str()).c_str(),columns[1],utf8(titles[1].c_str()).c_str());}
    // The cells matter only to rules of date or size. Folder and name rules alone look the item up for its path, kind or
    // extension, and a library
    // gives its dates unformatted ("2026/12/03:09:54:37.146"), so there only the names are compared.
    const bool compare=needsItems();
    if(!compare)has[0]=has[1]=false;
    for(int i:places){
        PITEMID_CHILD child=nullptr;
        if(FAILED(view->Item(i,&child)) || !child){sprintf_s(why,room,"no item at view position %d",i);return false;}
        STRRET own{};wchar_t ownName[260]{};
        bool named=SUCCEEDED(folder->GetDisplayNameOf(child,SHGDN_INFOLDER,&own)) && SUCCEEDED(StrRetToBufW(&own,child,ownName,ARRAYSIZE(ownName))) && name==ownName;
        // The size cell is "1KB" in details view and "1.00KB" in tiles and content: either is the item's.
        std::wstring expect[2],otherSize;
        if(has[0])expect[0]=detailText(folder.Get(),child,columns[0]);
        if(has[1]){expect[1]=sizeText(view.Get(),i);otherSize=detailText(folder.Get(),child,columns[1]);}
        CoTaskMemFree(child);
        if(!named){_snprintf_s(why,room,_TRUNCATE,"view position %d for \"%s\" holds \"%s\"",i,utf8(name.c_str()).c_str(),utf8(ownName).c_str());return false;}
        if(places.size()==1){
            if(has[1] && expect[1]!=shown[1] && otherSize==shown[1])expect[1]=otherSize;
            for(int k=0;k<2;++k)if(has[k] && expect[k]!=shown[k]){
                _snprintf_s(why,room,_TRUNCATE,"\"%s\" %s: the row shows \"%s\", its view item gives \"%s\"",utf8(name.c_str()).c_str(),k?"size":"date modified",
                          utf8(shown[k].c_str()).c_str(),utf8(expect[k].c_str()).c_str());
                return false;
            }
        }
    }
    const std::string unseen=compare?"not shown":"not compared";
    seen+=", \""+utf8(name.c_str())+"\" "+std::to_string(places.size())+" item(s), date cell "+(has[0]?"\""+utf8(shown[0].c_str())+"\" same":unseen)+
          ", size cell "+(has[1]?"\""+utf8(shown[1].c_str())+"\" same":unseen);
    return true;
}
// 0 while RegisterWindowMessage fails: asked again at the next use, until it gives the message
static UINT ruleChangedMessage(){
    static volatile LONG message;
    if(!message){const UINT got=RegisterWindowMessageW(L"FileTint.GlobalRuleChanged.v1");if(got)InterlockedExchange(&message,static_cast<LONG>(got));}
    return static_cast<UINT>(message);
}

static void watchAfterRule();
static LRESULT CALLBACK settingsChanged(HWND,UINT,WPARAM,LPARAM,UINT_PTR,DWORD_PTR);
static thread_local UINT_PTR rereadTimer;
// Every second while a read is owed: the rule change message to this window, as another program sends it
// (settingsChanged), its subclass set again should setting it have failed. A message lost on its way is sent again.
static void CALLBACK rereadRules(HWND,UINT,UINT_PTR id,DWORD){
    if(!rereading || !IsWindow(frame)){KillTimer(nullptr,id);if(id==rereadTimer)rereadTimer=0;return;}
    if(SetWindowSubclass(frame,settingsChanged,1,0))PostMessageW(frame,ruleChangedMessage(),0,0);
}
// a timer for a read that is owed, when there is none: set again at this window's next message or list paint should
// setting it fail
static void scheduleReread(){
    if(rereading && !rereadTimer && IsWindow(frame))rereadTimer=SetTimer(nullptr,0,1000,rereadRules);
}
// rules.ini was not read (Profile's failed, loadIni's false), or reading the rules or what follows it stopped for want
// of memory: no decision from before is kept, rows are left as they are, and the rules are read again every second,
// as for a rule change, until a read succeeds. That read also connects a window whose attach stopped so. A thread
// with no window yet has nothing to read again for: its next attach reads the rules.
static void recoverLater(){
    itemVerdicts.clear();
    if(!IsWindow(frame))return;
    rereading=true;
    scheduleReread();
}
static LRESULT CALLBACK settingsChanged(HWND window,UINT message,WPARAM wp,LPARAM lp,
                                        UINT_PTR id,DWORD_PTR){
    scheduleReread();
    // the apps' theme changed (Settings sends "ImmersiveColorSet" to every window; the text is not read, as lp may be
    // another program's value): rows with a dark theme's colours take the other ones, decided again as after a rule
    // change. File Explorer still gets the message.
    if(message==WM_SETTINGCHANGE && anyDark() && darkTheme()!=darkNow){
        logtext("theme changed to %s: rows decided again",darkNow?"light":"dark");
        PostMessageW(window,ruleChangedMessage(),0,0);
    }
    if(message==WM_NCDESTROY){
        RemoveWindowSubclass(window,settingsChanged,id);
    }else if(message && message==ruleChangedMessage()){
        if(deciding){changeWaiting=true;return 0;}
        try{
        // the rules and items are taken together, only when both were read whole: else the ones before stay, and the
        // read is done again (recoverLater)
        bool failed=false;
        auto fresh=readRules(true,&failed);
        std::vector<DirectItem> freshItems;std::map<std::wstring,size_t,NoCase> freshAt;
        if(failed || !loadItems(freshItems,freshAt)){recoverLater();return 0;}
        rules.swap(fresh);items.swap(freshItems);itemAt.swap(freshAt);darkNow=darkTheme();
        // the decisions from the items before name places in that list: gone before anything below can fail
        itemVerdicts.clear();itemsInView=false;
        itemsInView=itemsHere();
        rereading=false; // the rules and items are whole again
        logRule("rule changed");logItems("rule changed");
        // a window that opened while there was no usable rule never looked for its list: look now, as attach does
        if((!rules.empty() || !items.empty()) && !disabled && !ready && !listWindow && !skippedList){
            learned=false;reconnectPending=false;hostNode=nullptr;lastStyled=0;expires=~0ull;
            logtext("rule changed: this window had no connection, looking for its list");
            trace("attach",frame);
            watchAfterRule();
            return 0;
        }
        // a list a self-check refused is tried again, with every check, for the new rule at its next paint. The connected
        // list's rows stay as they are until then (viewUnsettled): it may show another folder now
        if(skippedList && IsWindow(skippedList)){
            HWND again=skippedList;
            if(again==listWindow)viewUnsettled=true; // before anything is released, so no moment goes unheld
            skippedList=nullptr;skippedView.Reset();reconnectPending=true;
            logtext("rule changed: try the refused list again at its next paint");
            RedrawWindow(again,nullptr,nullptr,RDW_INVALIDATE);
        }
        // a rule that now needs item data, a folder or the date and size cells while this list was connected without
        // looking for its view, reading its folder, check details, or comparing those cells: connect again, with every
        // check, at the list's next paint. Until then nothing is decided from item data or a folder: no sweep here
        // (rows needing them stay as they are, and folder rules paint nothing)
        const bool again=ready && IsWindow(listWindow) && ((viewDependent() && !viewSought) || ((anyFolder() || !items.empty()) && !folderRead) ||
                                                           (itemsNeeded() && !itemsChecked) || (needsItems() && !cellsChecked));
        if(!again)sweep("VIEW");
        // the sweep's line crosses only the first column of an icon, tile or multi-column list view, and its pass over
        // every item runs only for rules that need item data: decide every other row this helper watches as well, or
        // those keep the colours of the rules before the change. Not as a sweep: a row that needs item data keeps its
        // decision from the sweep above, or is left as it is (rows of this thread's other tabs are watched too, and the
        // item data comes from the connected list's folder only).
        if(!disabled){
            std::vector<void*> rows(watched.begin(),watched.end());
            for(void* row:rows){if(disabled)break;if(watched.count(row))updateBound(row,"RULE");}
        }
        if(again){
            reconnectPending=true;
            logtext("rule changed: reconnect for item data or the folder at the next paint");
            RedrawWindow(listWindow,nullptr,nullptr,RDW_INVALIDATE);
        }
        }catch(...){recoverLater();} // not enough memory
        return 0;
    }
    return DefSubclassProc(window,message,wp,lp);
}

static void tryConnect(const char* source);
static void hookPaint();
static bool connectCurrentView();
// The refused list window showing another view than when it was refused (a folder opened in the same window): it is
// checked again, as a new list is. The connected list's rows stay as they are until it connects again (viewUnsettled).
static bool shownAnew(HWND w){
    if(viewOf(w).Get()==skippedView.Get())return false;
    if(w==listWindow){reconnectPending=true;viewUnsettled=true;} // before anything is released, so no moment goes unheld
    skippedList=nullptr;skippedView.Reset();
    logtext("refused list shows another view: checked again");
    return true;
}
static LRESULT CALLBACK listPaint(HWND w,UINT msg,WPARAM wp,LPARAM lp,UINT_PTR id,DWORD_PTR){
    scheduleReread();
    if(msg==WM_NCDESTROY){
        if(w==listWindow){
            listWindow=nullptr;hostNode=nullptr;folderView.Reset();itemIndex.clear();indexedCount=-1;itemVerdicts.clear();
            viewFolder.clear();viewMixed=viewSought=folderRead=itemsChecked=cellsChecked=namesAsShown=itemsInView=false;
        }
        if(w==skippedList){skippedList=nullptr;skippedView.Reset();}
        RemoveWindowSubclass(w,listPaint,id);
        if(!ready && !disabled)hookPaint(); // this list went away before any row showed: wait for the next one
    }
    // a self-check refused this list: leave it as Explorer draws it, until it shows another view
    else if(disabled || (w==skippedList && !(msg==WM_PAINT && shownAnew(w)))){}
    // no row visible yet (empty folder), or the view was rebuilt: try around every paint of the list shown (another
    // tab's list, painted while it is not shown, would only have the shown one checked again)
    else if(msg==WM_PAINT && (!ready || (reconnectPending && w==activeList()))){
        tryConnect("before-paint");LRESULT result=DefSubclassProc(w,msg,wp,lp);tryConnect("after-paint");
        return result;
    }
    else if(w==listWindow && !reconnectPending && (msg==WM_PAINT || msg==WM_MOUSEWHEEL || msg==WM_VSCROLL)){
        if(msg==WM_PAINT)trace("list-paint",w);
        sweep();
        if(msg==WM_PAINT && !textColored.empty()){LRESULT result=DefSubclassProc(w,msg,wp,lp);repairAll();return result;}
    }
    // another tab's list, connected before or not yet (connectCurrentView), painted as the list shown: connect it, as
    // a view event does, so that one whose connection was put off (no row yet, another connection running) is not
    // left waiting for the next view event
    else if(msg==WM_PAINT && w!=listWindow && w==activeList()){
        LRESULT result=DefSubclassProc(w,msg,wp,lp);connectCurrentView();
        return result;
    }
    return DefSubclassProc(w,msg,wp,lp);
}
static thread_local const char* stage; // diagnosis: where the last colorRow attempt stopped
static thread_local unsigned attaches; // tabs whose attach reset the connection so far (attach)
// S_OK connected; S_FALSE or another failure: not ready yet, try again later; E_ABORT: refused (skipped or disabled).
// Not enough memory partway: E_OUTOFMEMORY, tried again later as another failure, and File Explorer's callbacks, which
// call this, see no exception.
static HRESULT colorRow(HWND candidate){
    // UI Automation pumps messages: a connection begun from a paint (tryConnect) and one from a view event
    // (connectCurrentView) do not run inside each other, or the outer one goes on with the state the inner one left. Nor
    // inside a row's decision or paint (styling), whose shell items pump messages: it would release the view and the item
    // index the decision reads. Either is tried again as a busy one is (the list's next paint, the view event's timer), one
    // put off for a decision also once nothing is decided (connectLater)
    static thread_local bool connecting;
    if(connecting || styling){stage="busy";if(styling)connectOwed=true;return S_FALSE;}
    const Flag inside(connecting);
    Deciding hold; // it pumps messages while it holds the rules and the item index
    const bool wasReady=ready;const unsigned attachesBefore=attaches;bool connected=false;
    try{
    stage="start";DWORD pid=0; GetWindowThreadProcessId(frame,&pid);
    if(pid!=GetCurrentProcessId())return E_ACCESSDENIED;
    if(disabled)return E_ABORT;
    HWND anchorList = candidate ? candidate : activeList();
    if(!anchorList){stage="no-list";return S_FALSE;}
    if(anchorList==skippedList){stage="skipped";return E_ABORT;}
    static thread_local ComPtr<IUIAutomation> u;
    HRESULT hr=S_OK;
    if(!u){
        hr=CoCreateInstance(CLSID_CUIAutomation,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&u));
        if(FAILED(hr))return hr;
        trace("uia-created-on-thread",frame,GetCurrentThreadId());
    }
    if(candidate)trace("uia-ready",candidate,GetCurrentThreadId());
    ComPtr<IUIAutomationElement> root,row;
    ComPtr<IUIAutomationCondition> name,kind,both;
    bool reconnect=candidate!=nullptr || (learned && listWindow);
    VARIANT v{};
    v.vt=VT_BOOL;v.boolVal=VARIANT_FALSE;
    hr=u->CreatePropertyCondition(UIA_IsOffscreenPropertyId,v,&name);
    if(FAILED(hr))return hr;
    if(FAILED(hr=u->ElementFromHandle(anchorList,&root)))return hr;
    if(candidate)trace("list-root-read",candidate);if(!name)return E_FAIL;
    v.vt=VT_I4;v.lVal=UIA_ListItemControlTypeId;
    if(FAILED(hr=u->CreatePropertyCondition(UIA_ControlTypePropertyId,v,&kind)))return hr;
    if(FAILED(hr=u->CreateAndCondition(name.Get(),kind.Get(),&both)))return hr;
    if(candidate)trace("lookup-start",candidate);if(FAILED(hr=root->FindFirst(TreeScope_Descendants,both.Get(),&row))||!row){stage="no-row";lastStyled=0;return E_FAIL;}
    trace("row-found",candidate);BOOL offscreen=TRUE;
    if(FAILED(row->get_CurrentIsOffscreen(&offscreen))||offscreen){stage="row-offscreen";lastStyled=0;return S_FALSE;}
    RECT r;
    if(FAILED(row->get_CurrentBoundingRectangle(&r)))return E_FAIL;
    if(candidate)trace("geometry-read",candidate);
    POINT p={r.left+48,(r.top+r.bottom)/2};
    HWND list=WindowFromPoint(p);bool under=false;
    // another program's window over the row: the window of this frame that is there under it
    if(list && GetAncestor(list,GA_ROOT)!=frame){
        list=frame;under=true;
        for(;;){
            POINT inside=p;ScreenToClient(list,&inside);
            HWND child=ChildWindowFromPointEx(list,inside,CWP_SKIPINVISIBLE|CWP_SKIPDISABLED|CWP_SKIPTRANSPARENT);
            if(!child || child==list)break;
            list=child;
        }
        if(list!=anchorList){stage="point-not-list";lastStyled=0;return S_FALSE;}
    }
    if((candidate && list!=candidate) || GetAncestor(list,GA_ROOT)!=frame||GetWindowThreadProcessId(list,nullptr)!=GetCurrentThreadId()){stage="point-not-list";lastStyled=0;return S_FALSE;}
    if(const char* missing=resolveExports()){skip(list,"dui70.dll export %s is missing",missing);return E_ABORT;}
    // Reconnecting to the list window this thread is already connected to: use that connection's DirectUI host. The
    // focused host is null while keyboard focus is outside DirectUI (the search box), so a view change made then never
    // reconnected. hostNode is cleared when the list window is destroyed (listPaint), and its window is the list or an
    // ancestor of it, so it cannot outlive the list. A new list window takes the host found in its own window data
    // (listHost), and only when there is none the focused host. Whether the two agree is logged whenever both exist.
    bool keepHost=reconnect && list==listWindow && hostNode && IsWindow(hostWindow) && (hostWindow==list || IsChild(hostWindow,list));
    const char* from=nullptr;
    void* own=keepHost?nullptr:listHost(list,&from);
    void* focus=keepHost?nullptr:focusedHost();
    if(focus)logtext("window data host = focused host: %s",!own?"none":own==focus?"yes":"no");
    void* host=keepHost?hostNode:own?own:focus;
    if(!host){stage="no-focus-host";return S_FALSE;}
    HWND base=keepHost?hostWindow:own?list:hostWindowOf(host);
    if(keepHost)logtext("host: kept from the last connection (%s)",hostWindow==list?"list window":"ancestor window");
    else if(own)logtext("host: from list window data (%s)",from);

    if(!base||GetAncestor(base,GA_ROOT)!=frame){stage="focus-elsewhere";return E_FAIL;}
    stage="no-ancestor-match";
    void* node=elementOf(row.Get(),pid,host,base);
    void* type=nullptr;
    if(!node || !readAt(node,0,&type,"row type") || (reconnect && type!=rowType)){
        if(disabled)return E_ABORT;
        logline("no matching live ancestor");return E_FAIL;
    }
    // Self-checks. The first one that disagrees hooks nothing for this list and names itself in command.log.
    char why[512];std::wstring anchorName,secondName;
    // UI Automation and shell items pump messages, so the list can change while it is checked. A row's element is found
    // again before it is used again; none when the row went away or was renamed. A check that fails then says nothing about
    // this list: it is tried again later, not refused.
    auto again=[&](IUIAutomationElement* at,const std::wstring& name)->void*{
        void* found=elementOf(at,pid,host,base);
        if(found && rowName(found)==name)return found;
        stage="row-changed";lastStyled=0;return nullptr;
    };
    if(!checkName(row.Get(),node,&anchorName,why,sizeof why)){
        if(disabled)return E_ABORT;
        if(!again(row.Get(),anchorName))return S_FALSE;
        skip(list,"check names: %s",why);return E_ABORT;
    }
    std::string names=why;
    // A second visible row when there is one, so a name source that happens to match once is not enough. It is the first
    // following row UI Automation names differently: with extensions hidden, "report.htm" and "report.html" both show
    // "report", and two such rows at the top refused the whole list. After 8 rows of the anchor's
    // name the last of them is checked, and the list is refused as before.
    ComPtr<IUIAutomationTreeWalker> walker;ComPtr<IUIAutomationElement> next;
    if(SUCCEEDED(u->CreateTreeWalker(both.Get(),&walker))){
        ComPtr<IUIAutomationElement> at=row;
        for(int hop=0;hop<8;++hop){
            ComPtr<IUIAutomationElement> after;BSTR label=nullptr;
            if(FAILED(walker->GetNextSiblingElement(at.Get(),&after)) || !after)break;
            next=after;at=after;
            bool same=SUCCEEDED(after->get_CurrentName(&label)) && label && anchorName==label;
            SysFreeString(label);
            if(!same)break;
        }
    }
    if(next){
        void *second=elementOf(next.Get(),pid,host,base),*secondType=nullptr;
        if(second && readAt(second,0,&secondType,"row type") && secondType==type){
            if(!checkName(next.Get(),second,&secondName,why,sizeof why)){
                if(disabled)return E_ABORT;
                if(!again(next.Get(),secondName))return S_FALSE;
                skip(list,"check names (second row): %s",why);return E_ABORT;
            }
            if(secondName==anchorName){
                if(!again(row.Get(),anchorName))return S_FALSE;
                skip(list,"check names: two rows both named %s",why);return E_ABORT;
            }
            names+=", ";names+=why;
        }
        if(disabled)return E_ABORT;
    }
    node=again(row.Get(),anchorName);
    if(!node)return S_FALSE;
    void* rowParent=parentNode(node);
    std::vector<void*> siblings;void* keeper=nullptr;
    bool listed=false;
    try{listed=childRows(getChildren(rowParent,&keeper),type,siblings);}catch(...){if(keeper)releaseValue(keeper);throw;}
    if(keeper)releaseValue(keeper);
    if(disabled)return E_ABORT;
    if(!listed || std::find(siblings.begin(),siblings.end(),node)==siblings.end()){
        skip(list,"check children: row %p is not in the children list of %p",node,rowParent);return E_ABORT;
    }
    if(!calibrate(node,why,sizeof why)){
        if(!disabled)skip(list,"check 4 listener: %s",why);
        return E_ABORT;
    }
    // the same for the row's container, and for the view read below: the list connected before, closed meanwhile, clears
    // it (listPaint)
    auto changed=[&]{
        node=again(row.Get(),anchorName);
        if(node && parentNode(node)==rowParent && (!viewDependent() || viewSought))return false;
        stage="list-changed";lastStyled=0;return true;
    };
    logtext("check names: ok, %s",names.c_str());
    logtext("check children: ok, %zu rows",siblings.size());
    logtext("check 4 listener: ok, %s",why);
    // from here the view's state is this list's: until a connection succeeds, no row is decided, and a list connected
    // before is connected again (at its next paint, or when its tab shows again) rather than used with this state
    viewUnsettled=true;if(ready)reconnectPending=true;
    itemVerdicts.clear();
    viewFolder.clear();viewMixed=viewSought=folderRead=itemsChecked=cellsChecked=namesAsShown=itemsInView=false;
    if(viewDependent()){
        // Without a view, rules that need item data refuse the list as before; folder rules and items painted directly
        // only paint nothing in it, and names are compared as shown (namesAsShown).
        viewSought=true;
        if(findView(list,why,sizeof why)){
            logtext("check view: ok, %s",why);
            if(anyFolder() || !items.empty()){
                readViewFolder();
                if(viewMixed)logtext("view folder: none of its own, each item's folder counts");
                else logtext("view folder: \"%s\"",utf8(viewFolder.c_str()).c_str());
                itemsInView=itemsHere();
                if(!items.empty())logtext("items painted directly: %s",itemsInView?"this view may show one, each row's path is looked up":"none on this view's drive");
            }
        }else if(needsItems()){
            if(changed())return S_FALSE;
            skip(list,"check view: %s",why);return E_ABORT;
        }
        else{
            namesAsShown=anyNames();
            logtext("check view: %s; folder rules paint nothing in this list%s",why,namesAsShown?", names are compared as shown":"");
        }
        if(itemsNeeded() && !namesAsShown){
            // the items could not be counted, or not enough memory for the index: not this list's fault, so it is tried
            // again at its next paint
            if(!buildIndex()){stage="no-index";lastStyled=0;return S_FALSE;}
            std::string seen;
            if(!checkDetails(u.Get(),row.Get(),anchorName,seen,why,sizeof why) ||
               (!secondName.empty() && !checkDetails(u.Get(),next.Get(),secondName,seen,why,sizeof why))){
                if(disabled)return E_ABORT;
                if((!secondName.empty() && !again(next.Get(),secondName)) || changed())return S_FALSE;
                if(needsItems() || (viewMixed && anyFolder())){skip(list,"check details: %s",why);return E_ABORT;}
                // only name rules needed the item data: compare names as shown, as before, rather than refuse the list
                namesAsShown=true;itemIndex.clear();indexedCount=-1;
                logtext("check details: %s; names are compared as shown, rows only the item could decide are not painted in this list",why);
            }else{
                logtext("check details: ok, %d items in the view%s",indexedCount,seen.c_str());
                itemsChecked=true;cellsChecked=needsItems();
            }
        }else{itemIndex.clear();indexedCount=-1;}
    }else{folderView.Reset();itemIndex.clear();indexedCount=-1;}
    if(changed())return S_FALSE; // nothing below pumps messages until the container is listened to
    // a tab attached meanwhile (from a message pumped above) left the connection waiting for the list it shows. When this
    // list is no longer the one shown, this one is not made: the rules that attach put off are read once this is done
    // (settingsChanged), which connects the list shown, or leaves attach's hook to wait for its first paint
    // (watchAfterRule). This list still shown is connected, and the tab's list when it shows (view events)
    if(attaches!=attachesBefore && list!=activeList()){stage="attached";lastStyled=0;return S_FALSE;}
    if(!reconnect){rowType=type;learned=true;}
    if(candidate)trace("anchor-verified",candidate);logtext("%s: \"%s\"",reconnect?"visible anchor":"named target",utf8(anchorName.c_str()).c_str());
    if(candidate)trace("anchor-log-finished",candidate);
    ready=true;reconnectPending=false;viewUnsettled=false;connected=true;
    hostWindow=base;listWindow=list;hostNode=host;
    childrenProperty=childrenPropertyOf();container=rowParent;
    if(candidate)trace("container-ready",candidate);if(!watched.count(container))addListener(container,&listener);
    if(candidate)trace("container-watched",candidate);keeper=nullptr;
    try{observeChildren(getChildren(container,&keeper));}catch(...){if(keeper)releaseValue(keeper);throw;}
    if(keeper)releaseValue(keeper);
    SetWindowSubclass(frame,settingsChanged,1,0);SetWindowSubclass(list,listPaint,1,0);logline("connected list",(LONG_PTR)list);if(under)logline("connected list under another window",(LONG_PTR)list);sweep("VIEW");logline("watched rows",watched.size());
    // Explorer is busy while a window opens and would otherwise repaint up to 0.2 s later
    RedrawWindow(list,nullptr,nullptr,RDW_INVALIDATE|RDW_UPDATENOW);
    if((anyText() || std::any_of(items.begin(),items.end(),[](const DirectItem& i){return (i.paint.text || i.dark.text) && !i.skip;})) && textUsable()){SetTimer(nullptr,0,700,repairLater);SetTimer(nullptr,0,1500,repairLater);}
    return S_OK;
    }catch(...){
        // Not enough memory. Before the view's state changed nothing is changed. After, rows are left as they are until
        // a connection succeeds (viewUnsettled, set above). A connection that had been made but not finished (its rows
        // not all watched or decided) is made again, with every check, at the list's next paint: a first one stays to be
        // made (ready as it was), so finishing it starts the view events.
        stage="no-memory";lastStyled=0;
        if(connected){ready=wasReady;reconnectPending=true;viewUnsettled=true;}
        return E_OUTOFMEMORY;
    }
}
static thread_local UINT_PTR pendingCheck;
static HWND activeList(){
    HWND result=nullptr;
    EnumChildWindows(frame, [](HWND w,LPARAM out)->BOOL {
        if(!IsWindowVisible(w))return TRUE;
        wchar_t c[80]{}, parent[80]{};
        GetClassNameW(w,c,80);GetClassNameW(GetParent(w),parent,80);
        if(wcscmp(c,L"DirectUIHWND") || wcscmp(parent,L"SHELLDLL_DefView"))return TRUE;
        *reinterpret_cast<HWND*>(out)=w;
        return FALSE;
    },reinterpret_cast<LPARAM>(&result));
    return result;
}
static thread_local bool checkingView;
static bool connectCurrentView(){
    if(checkingView || !fixtureView())return true;
    HWND w=activeList();
    if(!w){trace("no-list",w);return false;}
    if((w==listWindow && !reconnectPending) || w==skippedList)return true;
    trace("list-detected",w);
    HRESULT hr;
    {const Flag checking(checkingView);hr=colorRow(w);}
    trace("connect-return",w,hr);
    // not connected for now (not refused): tried again around this list's paints (listPaint), as the first list is.
    // Refused by a self-check: its paints are watched too, for when it shows another view (shownAnew)
    if(hr!=S_OK && (hr!=E_ABORT || w==skippedList) && IsWindow(w))SetWindowSubclass(w,listPaint,1,0);
    return hr==S_OK || hr==E_ABORT;
}
static void CALLBACK checkView(HWND,UINT,UINT_PTR id,DWORD){
    KillTimer(nullptr,id);
    if(id==pendingCheck)pendingCheck=0; // else connectLater's
    trace("retry-fired",nullptr);connectCurrentView();
}
// a timer of its own: a view event's connection that succeeds cancels only the timer it set (pendingCheck)
static void connectLater(){if(SetTimer(nullptr,0,16,checkView))connectOwed=false;}
static void CALLBACK viewEvent(HWINEVENTHOOK,DWORD event,HWND w,LONG object,LONG,DWORD,DWORD){
    if(!w || GetAncestor(w,GA_ROOT)!=frame || GetTickCount64()>=expires || checkingView)return;
    if(event==EVENT_OBJECT_SHOW && object!=OBJID_WINDOW)return;
    if(connectCurrentView()){
        if(pendingCheck){KillTimer(nullptr,pendingCheck);pendingCheck=0;}
    }else if(!pendingCheck){
        trace("retry-scheduled",w);pendingCheck=SetTimer(nullptr,0,16,checkView);
    }
}
static void startViewEvents(){
    static thread_local HWINEVENTHOOK show=SetWinEventHook(EVENT_OBJECT_SHOW,EVENT_OBJECT_SHOW,nullptr,viewEvent,GetCurrentProcessId(),GetCurrentThreadId(),WINEVENT_OUTOFCONTEXT);
    static thread_local HWINEVENTHOOK focus=SetWinEventHook(EVENT_OBJECT_FOCUS,EVENT_OBJECT_FOCUS,nullptr,viewEvent,GetCurrentProcessId(),GetCurrentThreadId(),WINEVENT_OUTOFCONTEXT);
    logline("event subscriptions ready",show && focus);
}
static void tryConnect(const char* source){
    static thread_local bool busy; // colorRow pumps messages through UI Automation, so the callers can re-enter
    if(busy || (ready && !reconnectPending) || disabled)return;
    const bool again=ready;
    HRESULT hr;
    {const Flag connecting(busy);trace(source,frame);hr=colorRow();trace(hr==S_OK?"connected":stage,frame,hr);}
    if(hr==S_OK && !again){startViewEvents();logline("attach finished",1);}
}
// Explorer starves timers while a window opens (measured: about 0.2 s after the list is visible),
// and the file list is painted by a sent WM_PAINT. So a thread hook waits for the list's first paint,
// then hands over to listPaint on that one window, which keeps trying around each paint until a row exists.
// shortcut: in a window that never shows a file list the hook stays for the window's lifetime (no measurable cost over 16 window opens), a timeout when that matters
static thread_local HHOOK paintHook;
static thread_local LONGLONG hookCalls,hookTicks; // diagnosis: what the hook costs over a window's lifetime
static LRESULT CALLBACK beforePaint(int code,WPARAM wp,LPARAM lp){
    LARGE_INTEGER enter,leave;QueryPerformanceCounter(&enter);
    auto sent=reinterpret_cast<CWPSTRUCT*>(lp);
    if(disabled){UnhookWindowsHookEx(paintHook);paintHook=nullptr;}
    else if(code==HC_ACTION && sent->message==WM_PAINT && sent->hwnd==activeList()){
        UnhookWindowsHookEx(paintHook);paintHook=nullptr;
        SetWindowSubclass(sent->hwnd,listPaint,1,0);
        tryConnect("before-paint");
    }
    QueryPerformanceCounter(&leave);++hookCalls;hookTicks+=leave.QuadPart-enter.QuadPart;
    return CallNextHookEx(nullptr,code,wp,lp);
}
static void hookPaint(){
    if(!paintHook)paintHook=SetWindowsHookExW(WH_CALLWNDPROC,beforePaint,nullptr,GetCurrentThreadId());
}
// A rule arrived for a window that had none: its list is usually painted already, so try it now and around its next
// paints (listPaint); with no list yet, wait for the first paint as attach does.
static void watchAfterRule(){
    if(paintHook)return;
    if(HWND list=activeList()){SetWindowSubclass(list,listPaint,1,0);tryConnect("rule-changed");}
    else hookPaint();
}
// Explorer runs each window on its own thread, so the thread_local state above is per window.
// shortcut: one painted view per window thread (tabs of one window share it, the newest wins), per-view state when every tab must stay painted
static bool attach(IUnknown* site,ComPtr<IShellBrowser>* keep){
    ComPtr<IServiceProvider> provider;ComPtr<IShellBrowser> browser;HWND window=nullptr;
    if(FAILED(site->QueryInterface(IID_PPV_ARGS(&provider))) ||
       FAILED(provider->QueryService(SID_STopLevelBrowser,IID_PPV_ARGS(&browser))) ||
       FAILED(browser->GetWindow(&window)) || !window){logline("attach without browser window");return false;}
    HWND root=GetAncestor(window,GA_ROOT);
    if(disabled){logtext("skipped: disabled earlier in this process");return false;}
    // the hook and subclass callbacks can run for as long as Explorer has windows: never unload
    static LONG pinned;if(!InterlockedExchange(&pinned,1))InterlockedIncrement(&locks);
    // Rule changes are heard from the window's start: a window opened before there was a rule, or whose first list a
    // self-check refused, connects when the rule changes (before, only a connected window listened). Heard before
    // anything here can run out of memory, so that the rules read again then (recoverLater) connect this window.
    frame=root;
    SetWindowSubclass(frame,settingsChanged,1,0);
    *keep=browser; // this tab: the caller lists it for check view
    logVersions();
    // the rules and items are taken together, only when both were read whole: else read again later (recoverLater). A row
    // decided or a list connected meanwhile (deciding: shell items and UI Automation pump messages, so a tab can attach
    // inside them) holds references into them: they are read once that is done, as a rule change is (settingsChanged)
    if(deciding)changeWaiting=true;
    else{
        bool failed=false;
        auto fresh=readRules(true,&failed);
        std::vector<DirectItem> freshItems;std::map<std::wstring,size_t,NoCase> freshAt;
        if(failed || !loadItems(freshItems,freshAt)){recoverLater();return false;}
        rules.swap(fresh);items.swap(freshItems);itemAt.swap(freshAt);darkNow=darkTheme();
        rereading=false; // the rules and items are whole again
    }
    itemVerdicts.clear(); // of this thread's connected tab: its decisions name places in the items read before
    if(rules.empty() && items.empty()){itemsInView=false;logline("attach without rule: waiting for one",(LONG_PTR)root);return false;}
    logline("attach frame",(LONG_PTR)root);logline("attach thread",GetCurrentThreadId());
    logRule("rule");logItems("rule");
    ready=false;learned=false;reconnectPending=false;hostNode=nullptr;listWindow=nullptr;lastStyled=0;skippedList=nullptr;skippedView.Reset();
    ++attaches;expires=~0ull;
    trace("attach",frame);
    hookPaint();
    return true;
}
// Explorer creates this for every new window (Browser Helper Objects key) and hands it the window.
class Loader final:public IObjectWithSite{
    ComPtr<IUnknown> site;
    Tab tab; // this helper's tab, listed in its thread's tabs while sited (the list holds a reference to this object)
    LONG refs=1;
public:
    Loader(){InterlockedIncrement(&locks);}~Loader(){InterlockedDecrement(&locks);}
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id,void** out)override{
        if(!out)return E_POINTER;
        *out=nullptr;
        if(id!=IID_IUnknown && id!=IID_IObjectWithSite)return E_NOINTERFACE;
        *out=static_cast<IObjectWithSite*>(this);AddRef();return S_OK;
    }
    HRESULT STDMETHODCALLTYPE SetSite(IUnknown* value)override{
        if(tab.browser){
            // Explorer calls this on the window's thread, whose list holds the tab: called elsewhere, it is left there
            // (with the list's reference) rather than taken out of a list another thread walks
            if(tab.thread!=GetCurrentThreadId())return E_UNEXPECTED;
            for(Tab** at=&tabs;*at;at=&(*at)->next)if(*at==&tab){*at=tab.next;break;}
            tab.next=nullptr;tab.browser.Reset();
            Release(); // the list's reference (the caller holds another)
        }
        site=value;
        if(!value){
            LARGE_INTEGER frequency;QueryPerformanceFrequency(&frequency);
            logline("detach frame",(LONG_PTR)frame);logline("detach still hooked",paintHook!=nullptr);
            logline("hook calls",hookCalls);logline("hook microseconds",hookTicks*1000000/frequency.QuadPart);
            logline("name lookups",nameCalls);logline("name microseconds",nameTicks*1000000/frequency.QuadPart);
            logline("item lookups",itemCalls);logline("item microseconds",itemTicks*1000000/frequency.QuadPart);
            logline("item index builds",indexBuilds);logline("item index microseconds",indexTicks*1000000/frequency.QuadPart);
            logline("direct item resolves",resolveCalls);logline("direct items resolved",resolvedItems);logline("direct item resolve microseconds",resolveTicks*1000000/frequency.QuadPart);
            logline("sweeps",sweepCalls);logline("sweep microseconds",sweepTicks*1000000/frequency.QuadPart);logline("sweep max microseconds",sweepMaxTicks*1000000/frequency.QuadPart);logline("sweeps over 8 ms",sweepsOver8);logline("sweeps over 16 ms",sweepsOver16);
            logline("container passes",containerPasses);logline("container rows",containerRows);logline("container max rows",containerMaxRows);logline("container lists not read (none, over 512 or unreadable)",containerTooLong);
        }
        else{
            try{attach(value,&tab.browser);}catch(...){recoverLater();} // not enough memory: connected when the rules are read again
            // listed last, in the order the tabs came, whether or not the attach finished
            if(tab.browser){Tab** end=&tabs;while(*end)end=&(*end)->next;*end=&tab;tab.thread=GetCurrentThreadId();AddRef();}
        }
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetSite(REFIID id,void** result)override{
        if(!result)return E_POINTER;
        *result=nullptr;return site?site->QueryInterface(id,result):E_FAIL;
    }
    ULONG STDMETHODCALLTYPE AddRef()override{return InterlockedIncrement(&refs);}
    ULONG STDMETHODCALLTYPE Release()override{auto n=InterlockedDecrement(&refs);if(!n)delete this;return n;}
};
// ---------- The File Explorer menu: FileTint in the older menu (under "Show more options") ----------
// It paints the chosen files and folders directly ([ItemN] in rules.ini), sets them not to be painted, takes that back,
// and opens the settings app. It never uses the window state above: it reads rules.ini itself when the menu opens and
// again when a command runs.
const CLSID MenuClsid={0xc22c7fc2,0xe8d7,0x44dd,{0xb5,0x90,0xf9,0x7d,0x8d,0x9e,0x4e,0xed}};
// the menu's languages (menuLanguages, English first) and their words (menuWords), which build.cmd makes from
// strings\<language>.json
#include "menu-strings.h"
// Windows' display language when the menu has words for it, else English (also for Traditional Chinese: zh.json is in
// Simplified). Language (a language's code, such as ko) in HKEY_CURRENT_USER\Software\FileTint, as LogFolder a value for
// the tests only, decides instead when the menu has words for it. Not the settings app's choice: File Explorer draws the
// menu with Windows' font, which on a Windows in another language can lack some of the language's letters.
using Lang=size_t; // the language's place in menuLanguages
static Lang menuLanguage(){
    auto find=[](const wchar_t* code){Lang l=0;while(l<std::size(menuLanguages) && _wcsicmp(code,menuLanguages[l]))++l;return l;};
    wchar_t value[16]{};DWORD size=sizeof value;
    if(SHRegGetValueW(HKEY_CURRENT_USER,L"Software\\FileTint",L"Language",SRRF_RT_REG_SZ,nullptr,value,&size)==ERROR_SUCCESS && find(value)<std::size(menuLanguages))return find(value);
    const LANGID ui=GetUserDefaultUILanguage();
    if(PRIMARYLANGID(ui)==LANG_CHINESE && SUBLANGID(ui)!=SUBLANG_CHINESE_SIMPLIFIED && SUBLANGID(ui)!=SUBLANG_CHINESE_SINGAPORE)return 0;
    wchar_t shown[16]{};
    if(GetLocaleInfoW(MAKELCID(ui,SORT_DEFAULT),LOCALE_SISO639LANGNAME,shown,16) && find(shown)<std::size(menuLanguages))return find(shown);
    return 0;
}
// the words in the menu's language, each {name} in them replaced by the value given for it
static std::wstring say(Lang l,Phrase p,std::initializer_list<std::pair<std::wstring,std::wstring>> values={}){
    const std::wstring text=menuWords[l][static_cast<size_t>(p)];
    std::wstring out;
    for(size_t i=0;i<text.size();++i){
        const size_t close=text[i]==L'{'?text.find(L'}',i):std::wstring::npos;
        auto value=values.end();
        if(close!=std::wstring::npos)value=std::find_if(values.begin(),values.end(),[&](const auto& v){return text.compare(i+1,close-i-1,v.first)==0;});
        if(value!=values.end()){out+=value->second;i=close;}else out+=text[i];
    }
    return out;
}
static std::wstring hexText(COLORREF c){
    wchar_t text[8];swprintf_s(text,L"#%02X%02X%02X",GetRValue(c),GetGValue(c),GetBValue(c));
    return text;
}
// A colour's name from its hue and lightness: white, gray and black when it has little colour; light colours by the
// names of the six the menu starts with (yellow, light green, mint, sky blue, pink, lavender) and peach; the others red,
// orange (brown when dark), yellow, green, teal, blue, purple, magenta.
static std::wstring colourName(COLORREF c,Lang lang){
    const double r=GetRValue(c)/255.0,g=GetGValue(c)/255.0,b=GetBValue(c)/255.0;
    const double hi=(std::max)({r,g,b}),lo=(std::min)({r,g,b}),l=(hi+lo)/2,d=hi-lo;
    auto pick=[lang](Phrase p){return say(lang,p);};
    if(l>=0.95)return pick(Phrase::Colour_White);
    if(l<=0.1)return pick(Phrase::Colour_Black);
    const double s=d/(1-std::fabs(2*l-1));
    if(s<0.15)return l>=0.85?pick(Phrase::Colour_White):pick(Phrase::Colour_Gray);
    const double h=hi==r?60*std::fmod((g-b)/d+6,6):hi==g?60*((b-r)/d+2):60*((r-g)/d+4);
    if(l>=0.7){
        if(h<20 || h>=290)return pick(Phrase::Colour_Pink);
        if(h<40)return pick(Phrase::Colour_Peach);
        if(h<70)return pick(Phrase::Colour_Yellow);
        if(h<150)return pick(Phrase::Colour_LightGreen);
        if(h<185)return pick(Phrase::Colour_Mint);
        if(h<250)return pick(Phrase::Colour_SkyBlue);
        return pick(Phrase::Colour_Lavender);
    }
    if(h<15 || h>=345)return pick(Phrase::Colour_Red);
    if(h<40)return l<0.35?pick(Phrase::Colour_Brown):pick(Phrase::Colour_Orange);
    if(h<70)return pick(Phrase::Colour_Yellow);
    if(h<160)return pick(Phrase::Colour_Green);
    if(h<200)return pick(Phrase::Colour_Teal);
    if(h<260)return pick(Phrase::Colour_Blue);
    if(h<290)return pick(Phrase::Colour_Purple);
    return pick(Phrase::Colour_Magenta);
}
// "노랑으로", "연두로": 로 after a last syllable without a final consonant or with ㄹ
static std::wstring withRo(const std::wstring& name){
    const wchar_t last=name.empty()?0:name.back();
    const bool plain=last<0xAC00 || last>0xD7A3 || (last-0xAC00)%28==0 || (last-0xAC00)%28==8;
    return name+(plain?L"로":L"으로");
}
// Black text on a light colour (where black reads better than white); otherwise the theme's text colour.
static bool lightColour(COLORREF c){
    auto linear=[](BYTE v){const double x=v/255.0;return x<=0.04045?x/12.92:std::pow((x+0.055)/1.055,2.4);};
    return 0.2126*linear(GetRValue(c))+0.7152*linear(GetGValue(c))+0.0722*linear(GetBValue(c))>0.179;
}
// A menu check-mark sized square of the colour with a darker edge (32 bits, opaque, so already premultiplied).
static HBITMAP swatch(COLORREF c){
    const int size=GetSystemMetrics(SM_CXMENUCHECK);
    BITMAPINFO info{};
    info.bmiHeader.biSize=sizeof info.bmiHeader;info.bmiHeader.biWidth=size;info.bmiHeader.biHeight=-size;
    info.bmiHeader.biPlanes=1;info.bmiHeader.biBitCount=32;info.bmiHeader.biCompression=BI_RGB;
    void* bits=nullptr;
    HBITMAP bitmap=CreateDIBSection(nullptr,&info,DIB_RGB_COLORS,&bits,nullptr,0);
    if(!bitmap)return nullptr;
    auto pixel=[](BYTE r,BYTE g,BYTE b){return 0xff000000u|static_cast<DWORD>(r)<<16|static_cast<DWORD>(g)<<8|b;};
    const DWORD fill=pixel(GetRValue(c),GetGValue(c),GetBValue(c));
    const DWORD edge=pixel(GetRValue(c)*3/5,GetGValue(c)*3/5,GetBValue(c)*3/5);
    DWORD* out=static_cast<DWORD*>(bits);
    for(int y=0;y<size;++y)for(int x=0;x<size;++x){
        const bool outside=x<1 || y<1 || x>=size-1 || y>=size-1,border=x==1 || y==1 || x==size-2 || y==size-2;
        out[y*size+x]=outside?0:border?edge:fill;
    }
    return bitmap;
}
// What a path is on its drive: the drive's serial number and the file's number there. Only on this PC's own disks, and
// not on FAT or exFAT (a file's number there can change when it is renamed), nor below a folder another drive is
// mounted on (resolveItems opens numbers on the drive the letter names).
struct Identity {bool hasVolume=false,hasId=false;DWORD volume=0;FILE_ID_128 id{};};
static Identity identify(const std::wstring& path){
    Identity result;
    const std::wstring root=rootOf(path);
    if(!localDrive(root))return result;
    DWORD oldMode=0;SetThreadErrorMode(SEM_FAILCRITICALERRORS,&oldMode); // an empty card reader fails, without asking for a disk
    struct Restore {DWORD mode;~Restore(){SetThreadErrorMode(mode,nullptr);}} restore{oldMode};
    DWORD rootSerial=0;
    if(!GetVolumeInformationW((root+L"\\").c_str(),nullptr,0,&rootSerial,nullptr,nullptr,nullptr,0))return result;
    HANDLE h=CreateFileW(path.c_str(),FILE_READ_ATTRIBUTES,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,nullptr,OPEN_EXISTING,FILE_FLAG_BACKUP_SEMANTICS,nullptr);
    if(h==INVALID_HANDLE_VALUE)return result;
    wchar_t system[MAX_PATH+1]{};DWORD serial=0;FILE_ID_INFO info{};
    if(GetVolumeInformationByHandleW(h,nullptr,0,&serial,nullptr,nullptr,system,MAX_PATH+1) && serial==rootSerial){
        result.hasVolume=true;result.volume=serial;
        if(_wcsnicmp(system,L"FAT",3) && _wcsicmp(system,L"exFAT") && GetFileInformationByHandleEx(h,FileIdInfo,&info,sizeof info)){
            result.hasId=true;result.id=info.FileId;
        }
    }
    CloseHandle(h);
    return result;
}
// Tells every File Explorer window and an open settings app that rules.ini changed. The settings window carries the
// window property FileTint.SettingsWindow (Program.SettingsMark), whatever language its title is in.
static void announce(){
    EnumWindows([](HWND w,LPARAM)->BOOL{
        wchar_t name[32]{};GetClassNameW(w,name,32);
        if(!wcscmp(name,L"CabinetWClass") || GetPropW(w,L"FileTint.SettingsWindow"))PostMessageW(w,ruleChangedMessage(),0,0);
        return TRUE;
    },0);
}
// FileTint.Settings.exe beside this DLL, with these arguments.
static bool openSettings(HWND owner,const std::wstring& args,bool ui=true){
    HMODULE self=nullptr;wchar_t module[MAX_PATH]{};
    if(!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,reinterpret_cast<LPCWSTR>(&openSettings),&self) ||
       !GetModuleFileNameW(self,module,MAX_PATH))return false;
    std::wstring exe=module;exe=exe.substr(0,exe.find_last_of(L'\\')+1)+L"FileTint.Settings.exe";
    SHELLEXECUTEINFOW run{sizeof run};
    run.fMask=SEE_MASK_NOASYNC|(ui?0:SEE_MASK_FLAG_NO_UI);run.hwnd=owner;run.lpFile=exe.c_str();run.lpParameters=args.empty()?nullptr:args.c_str();run.nShow=SW_SHOWNORMAL;
    logtext("menu: open the settings app %s",utf8(args.c_str()).c_str());
    return ShellExecuteExW(&run)!=FALSE;
}
// Korean in an error: TaskDialog breaks a line between any two Hangul syllables, so in the middle of a word. Once Windows
// has picked the dialog's width for the text, the text comes again with its lines broken at spaces only, each a little
// shorter than the room there is (a word longer than that is left for TaskDialog to break).
struct ErrorLines{const std::wstring& text;std::wstring lines;};
static HRESULT CALLBACK breakAtSpaces(HWND dialog,UINT event,WPARAM,LPARAM,LONG_PTR data){
    if(event!=TDN_CREATED)return S_OK;
    auto& error=*reinterpret_cast<ErrorLines*>(data);
    const UINT dpi=GetDpiForWindow(dialog);
    NONCLIENTMETRICSW metrics{sizeof metrics};
    RECT client{};
    if(!dpi || !SystemParametersInfoForDpi(SPI_GETNONCLIENTMETRICS,sizeof metrics,&metrics,0,dpi) || !GetClientRect(dialog,&client))return S_OK;
    // the room: the dialog less the icon's column on the left (53 at 96 dpi) and the margin on the right (under 14), less 8
    const int room=client.right-MulDiv(75,static_cast<int>(dpi),96);
    HDC dc=CreateCompatibleDC(nullptr);
    HFONT font=CreateFontIndirectW(&metrics.lfMessageFont);
    const HGDIOBJ was=dc && font && room>0?SelectObject(dc,font):nullptr;
    if(was){
        bool measured=true; // every width was measured: one that was not leaves the text there
        auto width=[&](const std::wstring& s){SIZE size{};if(!GetTextExtentPoint32W(dc,s.c_str(),static_cast<int>(s.size()),&size))measured=false;return size.cx;};
        int count=1;
        // nothing thrown goes back into Windows' code that called this: a text that cannot be made leaves the one there
        try{
            std::wstring line;
            for(size_t at=0;at<=error.text.size();){
                size_t end=error.text.find(L' ',at);if(end==std::wstring::npos)end=error.text.size();
                const std::wstring word=error.text.substr(at,end-at);
                if(line.empty())line=word;
                else if(width(line+L' '+word)<=room)line+=L' '+word;
                else{error.lines+=line+L'\n';line=word;++count;}
                at=end+1;
            }
            error.lines+=line;
        }catch(...){count=0;}
        SelectObject(dc,was);
        if(count && measured){
            SendMessageW(dialog,TDM_SET_ELEMENT_TEXT,TDE_CONTENT,reinterpret_cast<LPARAM>(error.lines.c_str()));
            RECT now{};const int after=GetClientRect(dialog,&now)?static_cast<int>(now.right):-1; // -1: not read
            logtext("menu: error text broken at spaces into %d lines for %d px (the dialog %d px wide at %u dpi, then %d)",count,room,static_cast<int>(client.right),dpi,after);
        }
    }
    if(font)DeleteObject(font);
    if(dc)DeleteDC(dc);
    return S_OK;
}
// tooMany: the items limit that painting would go over ("5,000" as the settings app shows it), or 0 when rules.ini was
// not read or written. excluding: the folder's empty space menu was changing the excluded folders, and tooMany is how
// many of those there can be
static void showError(HWND owner,int tooMany,Lang lang,bool excluding=false){
    const std::wstring main=say(lang,excluding?Phrase::CouldNotChange:Phrase::CouldNotPaint);
    std::wstring most=std::to_wstring(tooMany);
    wchar_t comma[4]=L",";GetLocaleInfoEx(LOCALE_NAME_USER_DEFAULT,LOCALE_STHOUSAND,comma,4); // Windows' own: 5.000 in German
    for(int at=static_cast<int>(most.size())-3;at>0;at-=3)most.insert(at,comma);
    const std::wstring content=say(lang,tooMany && excluding?Phrase::ExcludedFull:tooMany?Phrase::ItemsFull:Phrase::WriteFailed,{{L"most",most}});
    if(tooMany)logtext("menu: error shown, over %d %s",tooMany,excluding?"excluded folders":"items");else logtext("menu: error shown, rules.ini not read or written");
    // TaskDialogIndirect is in version 6 of comctl32 only, which File Explorer loads
    using Dialog=HRESULT(WINAPI*)(const TASKDIALOGCONFIG*,int*,int*,BOOL*);
    HMODULE common=GetModuleHandleW(L"comctl32.dll");
    auto dialog=common?reinterpret_cast<Dialog>(reinterpret_cast<void*>(GetProcAddress(common,"TaskDialogIndirect"))):nullptr;
    if(dialog){
        const std::wstring open=say(lang,Phrase::OpenSettingsApp),ok=say(lang,Phrase::OK);
        const TASKDIALOG_BUTTON buttons[]={{100,open.c_str()},{IDOK,ok.c_str()}};
        TASKDIALOGCONFIG config{sizeof config};
        config.hwndParent=owner;config.dwFlags=TDF_POSITION_RELATIVE_TO_WINDOW;config.pszWindowTitle=L"FileTint";config.pszMainIcon=TD_ERROR_ICON;
        config.pszMainInstruction=main.c_str();config.pszContent=content.c_str();config.cButtons=2;config.pButtons=buttons;config.nDefaultButton=IDOK;
        ErrorLines lines{content};
        if(!wcscmp(menuLanguages[lang],L"ko")){config.pfCallback=breakAtSpaces;config.lpCallbackData=reinterpret_cast<LONG_PTR>(&lines);}
        int pressed=0;
        if(SUCCEEDED(dialog(&config,&pressed,nullptr,nullptr))){if(pressed==100)openSettings(owner,L"");return;}
    }
    MessageBoxW(owner,(main+L"\n\n"+content).c_str(),L"FileTint",MB_OK|MB_ICONERROR);
}
// rules.ini as the menu sees it: the rules in file order, the items where they are now, and the last colour painted.
struct MenuData {
    bool read=false;                     // rules.ini was read, or is not there yet
    IniFile file;
    std::vector<GlobalRule> rules;       // without the new-rule window's rule
    std::vector<DirectItem> items;
    COLORREF last=RGB(0xFF,0xDB,0x6E);   // [Menu] LastColor, yellow when there is none
    int next=1;                          // the number a new item gets: the first [ItemN] that is not there
    int most=500;                        // the items limit (maxItems) as the file was read
    int end=0;                           // the last [ItemN] in a row from 1, past the items limit too
    std::vector<char> there;             // wide: [N] whether there is an [ItemN] after next, up to the limit
    std::map<std::wstring,int,NoCase> at; // where an item is now -> its index in items (the first there)
};
// Only the items that may be at a chosen path are followed (another drive may be slow, or asleep): those last known
// there, and those with a chosen file's number on its drive. The others stay without a place (now). wide: with the
// items after a missing number too (readItems), and which numbers have one (there), for writing new items.
static void loadMenuData(MenuData& d,const std::vector<std::wstring>& chosen,bool wide=false){
    const std::wstring path=dataPath(L"rules.ini");
    d.read=!path.empty() && loadIni(path,d.file);
    if(!d.read)return;
    d.items=readItems(d.file,wide);
    // the chosen files' numbers are read only when an item is followed by its number (Volume 0: any drive, as resolveItems)
    std::vector<Identity> ids(chosen.size());
    if(std::any_of(d.items.begin(),d.items.end(),[](const DirectItem& it){return it.hasId;}))
        for(size_t k=0;k<chosen.size();++k)ids[k]=identify(chosen[k]);
    // each item looks up its path and number among the chosen, instead of going through all of them
    const std::set<std::wstring,NoCase> paths(chosen.begin(),chosen.end());
    std::multimap<std::string,DWORD> numbers; // a chosen file's number (its 16 bytes) -> its drive
    for(const Identity& id:ids)if(id.hasId)numbers.emplace(std::string(reinterpret_cast<const char*>(id.id.Identifier),16),id.volume);
    std::vector<DirectItem> maybe;std::vector<size_t> at;
    for(size_t i=0;i<d.items.size();++i){
        const DirectItem& it=d.items[i];
        bool may=paths.count(it.path)>0;
        if(!may && it.hasId){
            const auto same=numbers.equal_range(std::string(reinterpret_cast<const char*>(it.id.Identifier),16));
            for(auto n=same.first;n!=same.second && !may;++n)may=!it.volume || it.volume==n->second;
        }
        if(may){maybe.push_back(it);at.push_back(i);}
    }
    resolveItems(maybe);
    for(size_t j=0;j<maybe.size();++j)d.items[at[j]].now=maybe[j].now;
    for(size_t i=0;i<d.items.size();++i)if(!d.items[i].now.empty())d.at.emplace(d.items[i].now,static_cast<int>(i));
    if(IniFile::Section* menu=d.file.find(L"Menu"))if(DWORD c=hexColour(IniFile::get(*menu,L"LastColor").c_str()))d.last=c&0xFFFFFF;
    const IniFile::Index named=d.file.index();
    d.most=maxItems();
    while(d.next<=d.most && IniFile::present(named,L"Item"+std::to_wstring(d.next)))++d.next;
    d.end=d.next-1;
    if(d.next>d.most)while(IniFile::present(named,L"Item"+std::to_wstring(d.end+1)))++d.end;
    if(wide){
        d.there.assign(d.most+2,0);
        for(int n=d.next+1;n<=d.most;++n)d.there[n]=IniFile::present(named,L"Item"+std::to_wstring(n))!=nullptr;
    }
}
// N of a section named [ItemN] as the readers name it ("Item" in any letter case, then N without a leading 0), else 0.
static int itemNumber(const std::wstring& name){
    if(name.size()<5 || name.size()>13 || CompareStringOrdinal(name.c_str(),4,L"Item",4,TRUE)!=CSTR_EQUAL || name[4]==L'0')return 0;
    int n=0;
    for(size_t i=4;i<name.size();++i){if(name[i]<L'0' || name[i]>L'9')return 0;n=n*10+(name[i]-L'0');}
    return n;
}
// The item painted directly at this chosen path, as File Explorer finds it: its index, or -1.
static int menuItem(const MenuData& d,const std::wstring& path){
    const auto found=d.at.find(path);
    return found==d.at.end()?-1:found->second;
}
// A label with a rule's name, whose '&' must not underline the next letter.
static std::wstring menuText(std::wstring text){
    for(size_t at=0;(at=text.find(L'&',at))!=std::wstring::npos;at+=2)text.insert(at,1,L'&');
    return text;
}
// The folders of [Exclude] in the menu's file, as readRules reads them: N of FolderN, the folder without a trailing
// backslash, and whether the folders inside it count; a malformed one is left out. *next: the first number without a
// folder.
struct Excluded {int number;std::wstring folder;bool subfolders;};
static std::vector<Excluded> excludedIn(IniFile& f,int* next){
    std::vector<Excluded> out;
    IniFile::Section* s=f.find(L"Exclude");
    int i=1;
    for(;s && i<=maxExcluded;++i){
        const std::wstring n=std::to_wstring(i);
        std::wstring folder=IniFile::get(*s,(L"Folder"+n).c_str());
        if(folder.empty())break;
        const std::wstring sub=IniFile::get(*s,(L"Subfolders"+n).c_str());
        if(folder.size()>1024 || (folder.size()==2 && folder[1]==L':'))continue;
        if(folder.back()==L'\\')folder.pop_back();
        if(!fullPath(folder) || (!sub.empty() && sub!=L"0" && sub!=L"1"))continue;
        out.push_back({i,folder,sub!=L"0"});
    }
    *next=i;
    return out;
}
class MenuHandler final:public IShellExtInit,public IContextMenu{
    enum {PaintLast,Colour1,MoreColours=Colour1+6,NewRule,OpenSettings,EditRule,Skip,RemoveDirect,NewRuleHere,Exclude,Include,CommandCount};
    LONG refs=1;
    std::wstring folder;                          // the folder whose empty space was clicked ("D:" for D:\); empty when files or folders were chosen
    std::vector<std::wstring> paths;              // the chosen files and folders that have a path
    std::vector<ComPtr<IShellItem2>> chosen;
    std::vector<HBITMAP> bitmaps;                 // the menu's colour squares, kept until the menu is gone
    std::vector<COLORREF> colours;                // the menu's six colours
    COLORREF lastShown=0;                         // the colour the menu names to paint with (PaintLast, MoreColours)
    bool offered[CommandCount]{};                 // the commands the menu shows
    std::vector<int> background;                  // the commands of a folder's empty space, by their id's offset
    int ruleSection=0;                            // the rule the menu names, for EditRule
    Lang lang=0;
    HBITMAP square(COLORREF c){HBITMAP b=swatch(c);if(b)bitmaps.push_back(b);return b;}
    // Paints (colour), sets not to be painted (Skip), takes the item away (RemoveDirect; with several chosen only the
    // painted ones, as the menu's count says), or paints those not yet painted directly (MoreColours). False: rules.ini
    // was not read or written; *tooMany: there would be more items than the limit, which it is (else 0).
    bool change(int command,COLORREF colour,int* tooMany){
        *tooMany=0;
        RulesLock lock;
        if(!lock.ok)return false;
        LARGE_INTEGER enter,leave,frequency;QueryPerformanceCounter(&enter);
        MenuData d;loadMenuData(d,paths,command!=RemoveDirect);
        if(!d.read)return false;
        // The order the chosen are taken in: those with an item that is read, those with none, then those whose item is
        // after a missing number (not read until now), the farthest first. One without an item that is read takes the
        // first free number, after which the items up to the next missing number are read too: a chosen one among them
        // is then changed where it is. So no item is written over, no number is taken for an item that comes to be read
        // anyway, and what is painted and how many numbers are taken do not depend on the order File Explorer gives the
        // chosen in.
        struct Chosen {int key,at;const std::wstring* path;};
        std::vector<Chosen> order;
        for(auto& path:paths){
            const int at=menuItem(d,path);
            order.push_back({at<0?0:d.items[at].section<d.next?-1:d.most+1-d.items[at].section,at,&path});
        }
        std::stable_sort(order.begin(),order.end(),[](const Chosen& a,const Chosen& b){return a.key<b.key;});
        std::vector<int> gone;
        for(auto& one:order){
            const std::wstring& path=*one.path;
            const DirectItem* item=one.at>=0 && d.items[one.at].section<d.next?&d.items[one.at]:nullptr; // an item that is read
            if(command==RemoveDirect){if(item && (paths.size()==1 || !item->skip))gone.push_back(item->section);continue;}
            if(command==MoreColours && item && !item->skip && item->paint.color)continue;
            const int number=item?item->section:d.next;
            if(!item){
                if(d.next>d.most){*tooMany=d.most;return false;}
                do ++d.next;while(d.next<=d.most && d.there[d.next]);
            }
            const std::wstring name=L"Item"+std::to_wstring(number);
            IniFile::Section* s=d.file.find(name);
            if(!s)s=&d.file.add(name);
            const Identity id=identify(path);
            wchar_t volume[12]{},number128[40]{};
            if(id.hasVolume)swprintf_s(volume,L"%08lX",id.volume);
            if(id.hasId)for(int i=0;i<16;++i)swprintf_s(number128+i*2,3,L"%02X",id.id.Identifier[i]);
            IniFile::set(*s,L"Path",path);IniFile::set(*s,L"Volume",volume);IniFile::set(*s,L"FileId",number128);
            if(command==Skip)IniFile::set(*s,L"Skip",L"1");
            else{
                IniFile::set(*s,L"Color",hexText(colour));IniFile::set(*s,L"TextColor",lightColour(colour)?L"#000000":L"");IniFile::set(*s,L"Skip",L"");
                // one colour from the menu: for both themes, so a dark theme's colours and a gradient set before go
                IniFile::set(*s,L"DarkColor",L"");IniFile::set(*s,L"DarkTextColor",L"");
                IniFile::set(*s,L"Gradient",L"");IniFile::set(*s,L"EndColor",L"");IniFile::set(*s,L"DarkEndColor",L"");
            }
        }
        // taken away: the items after one move up a place for each taken away before them, in order, past the items
        // limit too (the first past it comes within the limit, as the settings app's saving does), so that they stay in
        // a row from 1 and keep their order (of two at one place the first paints). A later section of a name, which is
        // not read, goes along with the first of that name, so that none comes to be read in its place.
        if(!gone.empty()){
            std::vector<int> to(d.end+1,-1);
            for(int n:gone)to[n]=0;
            for(int n=1,k=0;n<=d.end;++n)if(to[n])to[n]=++k;
            std::vector<IniFile::Section> kept;kept.reserve(d.file.sections.size());
            for(auto& s:d.file.sections){
                const int n=itemNumber(s.name);
                if(n>=1 && n<=d.end){if(!to[n])continue;s.name=L"Item"+std::to_wstring(to[n]);}
                kept.push_back(std::move(s));
            }
            d.file.sections=std::move(kept);
        }
        if(command!=Skip && command!=RemoveDirect){
            IniFile::Section* menu=d.file.find(L"Menu");
            if(!menu)menu=&d.file.add(L"Menu");
            IniFile::set(*menu,L"LastColor",hexText(colour));
        }
        if(!saveIni(dataPath(L"rules.ini"),d.file))return false;
        QueryPerformanceCounter(&leave);QueryPerformanceFrequency(&frequency);
        logtext("menu: command %d on %zu item(s), colour %s, %d items in a row as read, %.1f ms",command,paths.size(),utf8(hexText(colour).c_str()).c_str(),
                d.end,1000.0*(leave.QuadPart-enter.QuadPart)/frequency.QuadPart);
        announce();
        return true;
    }
    // Takes the folder (and the folders inside it) out of the rules for every folder, or with back puts it in again:
    // the folder's FolderN is taken out of [Exclude] and those after it move up, so that they stay in a row from 1.
    // False: rules.ini was not read or written; *tooMany: there are as many excluded folders as there can be (else 0).
    bool exclude(bool back,int* tooMany){
        *tooMany=0;
        RulesLock lock;
        if(!lock.ok)return false;
        const std::wstring path=dataPath(L"rules.ini");
        IniFile f;
        if(path.empty() || !loadIni(path,f))return false;
        int next=1;
        const std::vector<Excluded> now=excludedIn(f,&next);
        const bool there=std::any_of(now.begin(),now.end(),[&](const Excluded& e){return sameText(e.folder,folder);});
        if(there==!back)return true; // another window made the change already
        IniFile::Section* s=f.find(L"Exclude");
        // N of a line "FolderN=" or "SubfoldersN=" (written without a leading 0; one of more than 4 digits counts as
        // 10000), *at and *digits: where N is in the line and how long; 0 for any other line
        auto numbered=[](const std::wstring& line,size_t* at,size_t* digits){
            std::wstring k,v;
            if(!IniFile::keyOf(line,k,v))return 0;
            for(const wchar_t* name:{L"Folder",L"Subfolders"}){
                const size_t length=wcslen(name);
                if(k.size()<=length || !sameText(k.substr(0,length),name))continue;
                const std::wstring n=k.substr(length);
                if(n.find_first_not_of(L"0123456789")!=std::wstring::npos || n[0]==L'0')return 0;
                size_t end=line.find(L'=');
                while(line[end-1]<=L' ')--end; // the key is not empty
                *at=end-n.size();*digits=n.size();
                return n.size()>4?10000:std::stoi(n);
            }
            return 0;
        };
        if(!back){
            if(next>maxExcluded){*tooMany=maxExcluded;return false;}
            if(!s)s=&f.add(L"Exclude");
            const std::wstring n=std::to_wstring(next);
            // the lines of the numbers after the missing one, which are not read, take the next number each: the
            // number after the new folder stays missing, so none of them comes to be read. Only the number changes in
            // its line, counted up as text (any length).
            for(auto& line:s->lines){
                size_t at=0,digits=0;
                if(numbered(line,&at,&digits)<=next)continue;
                size_t i=at+digits;
                while(i>at && line[i-1]==L'9')line[--i]=L'0';
                if(i>at)++line[i-1];else line.insert(at,1,L'1');
            }
            IniFile::set(*s,(L"Folder"+n).c_str(),folder.size()==2?folder+L"\\":folder);IniFile::set(*s,(L"Subfolders"+n).c_str(),L"1");
        }else{
            // every FolderN in the row, a malformed one too, as written; then those kept, numbered again from 1
            std::vector<std::pair<std::wstring,std::wstring>> kept;
            for(int i=1;i<next;++i){
                const std::wstring n=std::to_wstring(i);
                const bool gone=std::any_of(now.begin(),now.end(),[&](const Excluded& e){return e.number==i && sameText(e.folder,folder);});
                if(!gone)kept.emplace_back(IniFile::get(*s,(L"Folder"+n).c_str()),IniFile::get(*s,(L"Subfolders"+n).c_str()));
            }
            // every line of those numbers goes, a second one of a number too: it was not read and must not come to be
            s->lines.erase(std::remove_if(s->lines.begin(),s->lines.end(),[&](const std::wstring& line){
                size_t at=0,digits=0;const int number=numbered(line,&at,&digits);
                return number && number<next;
            }),s->lines.end());
            for(size_t i=0;i<kept.size();++i){
                const std::wstring n=std::to_wstring(i+1);
                IniFile::set(*s,(L"Folder"+n).c_str(),kept[i].first);IniFile::set(*s,(L"Subfolders"+n).c_str(),kept[i].second);
            }
        }
        if(!saveIni(path,f))return false;
        logtext("menu: folder \"%s\" %s",utf8(folder.c_str()).c_str(),back?"is no longer excluded":"excluded");
        announce();
        return true;
    }
    // The menu of a folder's empty space: a rule for the folder, the folder out of the rules for every folder or back
    // in them, and the settings app at the folder.
    HRESULT backgroundMenu(HMENU menu,UINT index,UINT first,UINT lastId){
        HMENU sub=nullptr;
        auto drop=[&]{if(sub)DestroyMenu(sub);std::fill(std::begin(offered),std::end(offered),false);};
        try{
            int highest=-1;bool failed=false;
            lang=menuLanguage();
            sub=CreatePopupMenu();
            if(!sub)return E_FAIL;
            // the commands take the ids from the first on, in the menu's order (background), so that three ids are enough
            background.clear();
            auto add=[&](int command,const std::wstring& text){
                MENUITEMINFOW mi{sizeof mi};
                mi.fMask=MIIM_STRING|MIIM_STATE|(command>=0?MIIM_ID:0);
                mi.wID=command>=0?first+static_cast<UINT>(background.size()):0;mi.fState=command>=0?MFS_ENABLED:MFS_DISABLED;
                mi.dwTypeData=const_cast<wchar_t*>(text.c_str());
                if(!InsertMenuItemW(sub,GetMenuItemCount(sub),TRUE,&mi)){failed=true;return;}
                if(command>=0){offered[command]=true;background.push_back(command);highest=static_cast<int>(background.size())-1;}
            };
            // excluded itself (it can be put back), or inside an excluded folder (then that one is to be put back: putting
            // this one back alone would not paint it)
            bool itself=false,inside=false;
            IniFile f;int next=1;
            const std::wstring path=dataPath(L"rules.ini");
            if(!path.empty() && loadIni(path,f))for(auto& e:excludedIn(f,&next)){
                GlobalRule around;around.folder=e.folder;
                if(sameText(e.folder,folder))itself=true;
                else if(e.subfolders && inFolder(around,folder))inside=true;
            }
            // the folder as a path ("D:\"), a long one with its middle left out
            std::wstring shown=folder.size()==2?folder+L"\\":folder;
            if(shown.size()>60){
                // not between the two halves of one character (a surrogate pair)
                size_t head=28,tail=shown.size()-31;
                if(IS_HIGH_SURROGATE(shown[head-1]))--head;
                if(IS_LOW_SURROGATE(shown[tail]))++tail;
                shown=shown.substr(0,head)+L"…"+shown.substr(tail);
            }
            add(-1,menuText(shown));
            add(NewRuleHere,say(lang,Phrase::NewRuleHere));
            if(inside)add(-1,say(lang,Phrase::AroundExcluded));
            else if(itself)add(Include,say(lang,Phrase::Include));
            else add(Exclude,say(lang,Phrase::Exclude));
            MENUITEMINFOW mark{sizeof mark};mark.fMask=MIIM_FTYPE;mark.fType=MFT_SEPARATOR;InsertMenuItemW(sub,GetMenuItemCount(sub),TRUE,&mark);
            add(OpenSettings,say(lang,Phrase::Settings));
            MENUITEMINFOW top{sizeof top};
            top.fMask=MIIM_STRING|MIIM_SUBMENU;top.dwTypeData=const_cast<wchar_t*>(L"FileTint");top.hSubMenu=sub;
            // an entry that could not be put in, or more commands than the ids given: no menu
            if(failed || static_cast<UINT>(highest)>lastId-first){drop();return failed?E_FAIL:MAKE_HRESULT(SEVERITY_SUCCESS,0,0);}
            if(!InsertMenuItemW(menu,index,TRUE,&top)){drop();return E_FAIL;}
            return MAKE_HRESULT(SEVERITY_SUCCESS,0,static_cast<USHORT>(highest+1));
        }catch(...){drop();return E_FAIL;}
    }
public:
    MenuHandler(){InterlockedIncrement(&locks);}
    ~MenuHandler(){for(HBITMAP b:bitmaps)DeleteObject(b);InterlockedDecrement(&locks);}
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id,void** out)override{
        if(!out)return E_POINTER;
        *out=nullptr;
        if(id==IID_IUnknown || id==IID_IShellExtInit)*out=static_cast<IShellExtInit*>(this);
        else if(id==IID_IContextMenu)*out=static_cast<IContextMenu*>(this);
        else return E_NOINTERFACE;
        AddRef();return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef()override{return InterlockedIncrement(&refs);}
    ULONG STDMETHODCALLTYPE Release()override{auto n=InterlockedDecrement(&refs);if(!n)delete this;return n;}
    HRESULT STDMETHODCALLTYPE Initialize(PCIDLIST_ABSOLUTE folderId,IDataObject* data,HKEY)override{
        try{
            paths.clear();chosen.clear();folder.clear();
            if(!data && folderId){ // the empty space of a folder: the folder, when its items are files (not a zip file)
                ComPtr<IShellItem> item;SFGAOF attributes=0;
                if(FAILED(SHCreateItemFromIDList(folderId,IID_PPV_ARGS(&item))) || FAILED(item->GetAttributes(SFGAO_FILESYSTEM|SFGAO_STREAM|SFGAO_FOLDER,&attributes)) ||
                   (attributes&(SFGAO_FILESYSTEM|SFGAO_STREAM|SFGAO_FOLDER))!=(SFGAO_FILESYSTEM|SFGAO_FOLDER))return E_FAIL;
                const std::wstring path=itemPath(item.Get());
                if(path.empty() || path.size()>1024 || !fullPath(path))return E_FAIL;
                folder=path;
                return S_OK;
            }
            ComPtr<IShellItemArray> array;DWORD count=0;
            if(!data || FAILED(SHCreateShellItemArrayFromDataObject(data,IID_PPV_ARGS(&array))) || FAILED(array->GetCount(&count)))return E_FAIL;
            for(DWORD i=0;i<count;++i){
                ComPtr<IShellItem> item;ComPtr<IShellItem2> item2;
                if(FAILED(array->GetItemAt(i,&item)) || FAILED(item.As(&item2)))continue;
                const std::wstring path=itemPath(item.Get());
                if(path.size()>1024 || !fullPath(path))continue; // a drive, or nothing with a path of its own (inside a zip file)
                paths.push_back(path);chosen.push_back(item2);
            }
            // with one of them left out the menu would name fewer than were chosen: no menu
            if(paths.empty() || paths.size()!=count){paths.clear();chosen.clear();return E_FAIL;}
            return S_OK;
        }catch(...){return E_FAIL;}
    }
    HRESULT STDMETHODCALLTYPE QueryContextMenu(HMENU menu,UINT index,UINT first,UINT lastId,UINT flags)override{
        std::fill(std::begin(offered),std::end(offered),false);
        // CMF_OPTIMIZEFORINVOKE: a verb by name is to be run, and this menu has none
        if((flags&(CMF_DEFAULTONLY|CMF_OPTIMIZEFORINVOKE)) || (paths.empty() && folder.empty()) || lastId<first)return MAKE_HRESULT(SEVERITY_SUCCESS,0,0);
        if(!folder.empty())return backgroundMenu(menu,index,first,lastId);
        HMENU palette=nullptr,sub=nullptr;bool paletteIn=false,failed=false;
        // a menu not put in its parent is freed here (the palette with the submenu once it is in it), and no command is offered
        auto drop=[&]{if(sub)DestroyMenu(sub);if(palette && !paletteIn)DestroyMenu(palette);std::fill(std::begin(offered),std::end(offered),false);};
        try{
            int highest=-1;
            lang=menuLanguage();
            bool rulesFailed=false;
            MenuData d;d.rules=readRules(false,&rulesFailed);loadMenuData(d,paths); // the rules only for the menu shown: a command does not use them
            lastShown=d.last;
            // the six colours: the last painted, the items' from the newest, the rules' in their order, then the six to start with
            colours.clear();
            auto offer=[&](COLORREF c){if(colours.size()<6 && std::find(colours.begin(),colours.end(),c)==colours.end())colours.push_back(c);};
            offer(d.last);
            for(auto i=d.items.rbegin();i!=d.items.rend();++i)if(i->paint.color)offer(i->paint.color&0xFFFFFF);
            std::vector<GlobalRule> inOrder=d.rules;
            std::stable_sort(inOrder.begin(),inOrder.end(),[](const GlobalRule& a,const GlobalRule& b){return a.section<b.section;});
            for(auto& r:inOrder)if(!r.none)offer(r.color&0xFFFFFF);
            for(COLORREF c:{RGB(0xFF,0xDB,0x6E),RGB(0xBF,0xE8,0xC4),RGB(0xB6,0xEA,0xDA),RGB(0xD3,0xE2,0xFF),RGB(0xFF,0xD3,0xE6),RGB(0xE2,0xD6,0xFF)})offer(c);
            auto add=[&](HMENU m,int command,const std::wstring& text,HBITMAP bitmap=nullptr,HMENU child=nullptr){
                MENUITEMINFOW mi{sizeof mi};
                mi.fMask=MIIM_STRING|MIIM_STATE|(command>=0?MIIM_ID:0)|(bitmap?MIIM_BITMAP:0)|(child?MIIM_SUBMENU:0);
                mi.wID=command>=0?first+command:0;mi.fState=command>=0 || child?MFS_ENABLED:MFS_DISABLED;
                mi.dwTypeData=const_cast<wchar_t*>(text.c_str());mi.hbmpItem=bitmap;mi.hSubMenu=child;
                if(!InsertMenuItemW(m,GetMenuItemCount(m),TRUE,&mi)){failed=true;return;}
                if(child==palette)paletteIn=true;
                if(command>=0){offered[command]=true;highest=(std::max)(highest,command);}
            };
            auto line=[](HMENU m){MENUITEMINFOW mi{sizeof mi};mi.fMask=MIIM_FTYPE;mi.fType=MFT_SEPARATOR;InsertMenuItemW(m,GetMenuItemCount(m),TRUE,&mi);};
            palette=CreatePopupMenu();sub=CreatePopupMenu();
            if(!palette || !sub){drop();return E_FAIL;}
            for(size_t i=0;i<colours.size();++i){
                std::wstring name=colourName(colours[i],lang);
                bool twin=false; // two colours of one name: both get their code
                for(size_t j=0;j<colours.size();++j)if(j!=i && colourName(colours[j],lang)==name)twin=true;
                add(palette,Colour1+static_cast<int>(i),twin?name+L" "+hexText(colours[i]):name,square(colours[i]));
            }
            line(palette);add(palette,MoreColours,say(lang,Phrase::MoreColours));
            const std::wstring lastName=colourName(d.last,lang),lastLower=[&]{std::wstring t=lastName;for(auto& ch:t)ch=towlower(ch);return t;}();
            // painting with the last colour: {colour} its name, {colourLower} in small letters, {colourRo} with 로 or 으로
            auto paintLast=[&](Phrase p,const std::wstring& n){return say(lang,p,{{L"colour",lastName},{L"colourLower",lastLower},{L"colourRo",withRo(lastName)},{L"n",n}});};
            auto ruleLabel=[&](const GlobalRule& r){std::wstring n=IniFile::trim(r.name);return menuText(n);};
            const std::wstring settings=say(lang,Phrase::Settings);
            if(paths.size()==1){
                const int at=menuItem(d,paths[0]);
                const DirectItem* item=at>=0?&d.items[at]:nullptr;
                // the rule the item meets: the one painting it, or (painted directly) the one taking the direct colour off leaves;
                // -2: not told (a value not read)
                const int rule=ruleFor(d.rules,itemName(chosen[0].Get()),chosen[0].Get(),true,L"");
                const GlobalRule* r=rule>=0?&d.rules[rule]:nullptr;
                const std::wstring named=r?ruleLabel(*r):L"";
                ruleSection=r?r->section:0;
                // the new-rule window open (preview.ini there): File Explorer paints with its rule too. Where that rule
                // paints the item (or would, once the item's own setting goes), the first line says so and what comes
                // after the item's setting goes is not told: that then hangs on whether the rule is added. The commands
                // stay those of the saved rules: the window's rule is none to edit, nor its colour one to offer.
                // shownMay: the window's rule paints it or may (its rules or the item's facts not read)
                const GlobalRule* shown=nullptr;bool shownMay=false;
                std::vector<GlobalRule> withShown;
                const std::wstring shownAt=dataPath(L"preview.ini");
                if(!shownAt.empty() && GetFileAttributesW(shownAt.c_str())!=INVALID_FILE_ATTRIBUTES){
                    bool shownFailed=false;
                    withShown=readRules(true,&shownFailed);
                    const int s=shownFailed?-2:ruleFor(withShown,itemName(chosen[0].Get()),chosen[0].Get(),true,L"");
                    if(s>=0 && withShown[s].section==0)shown=&withShown[s]; // the saved rules' sections start at 1
                    shownMay=shown || s==-2;
                }
                const bool dark=darkTheme(); // the squares show the colour the row has in the apps' theme now
                auto ruleSquare=[&](const GlobalRule& g){return square((dark && g.darkColor?g.darkColor:g.color)&0xFFFFFF);};
                // the row is not painted, whatever the item meets alone: items shown with its name disagree. The first
                // line says so; the commands stay those of the item.
                const bool twin=namesakesDisagree(paths[0],itemName(chosen[0].Get()));
                if(item && !item->skip){ // c: painted directly
                    if(twin)add(sub,-1,say(lang,Phrase::SameName));
                    else add(sub,-1,say(lang,Phrase::PaintedDirectly),square((dark && item->dark.color?item->dark.color:item->paint.color)&0xFFFFFF));
                    add(sub,-1,say(lang,Phrase::PaintAnother),nullptr,palette);
                    // what the row shows once it goes, unless that cannot be told: the rules not read or the rule not told, or
                    // another item at this place (written by hand), which then paints: a later one, or the first past the
                    // items limit, which then comes within it (its path as written: it is not followed), or the items of its
                    // name, which may then agree
                    const IniFile::Section* past=d.end>d.most?d.file.find(L"Item"+std::to_wstring(d.most+1)):nullptr;
                    const bool unsure=rulesFailed || rule==-2 || shownMay || twin || (past && sameText(IniFile::get(*past,L"Path"),item->now)) ||
                                      std::any_of(d.items.begin()+at+1,d.items.end(),[&](const DirectItem& it){return sameText(it.now,item->now);});
                    add(sub,RemoveDirect,unsure?say(lang,Phrase::RemoveDirect):
                                         !r?say(lang,Phrase::RemoveDirectNoRule):
                                         named.empty()?say(lang,Phrase::RemoveDirectUntitled):
                                         say(lang,Phrase::RemoveDirectRule,{{L"name",named}}));
                }else if(item){ // d: set not to be painted
                    add(sub,-1,twin?say(lang,Phrase::SameName):
                               !r || shownMay?say(lang,Phrase::NotPainted):
                               named.empty()?say(lang,Phrase::NotPaintedUntitled):
                               say(lang,Phrase::NotPaintedRule,{{L"name",named}}));
                    add(sub,RemoveDirect,say(lang,Phrase::PaintByRulesAgain));
                    add(sub,-1,say(lang,Phrase::PaintThisAnother),nullptr,palette);
                }else if(r){ // b: painted by a rule
                    if(twin)add(sub,-1,say(lang,Phrase::SameName));
                    else if(shown)add(sub,-1,say(lang,Phrase::PaintedByPreview),ruleSquare(*shown));
                    else add(sub,-1,named.empty()?say(lang,Phrase::PaintedByUntitled):
                                    say(lang,Phrase::PaintedByRule,{{L"name",named}}),ruleSquare(*r));
                    add(sub,EditRule,named.empty()?say(lang,Phrase::EditUntitled):
                                     say(lang,Phrase::EditRule,{{L"name",named}}));
                    add(sub,Skip,say(lang,Phrase::Skip));
                    add(sub,-1,say(lang,Phrase::PaintThisAnother),nullptr,palette);
                }else{ // a: not painted
                    if(twin)add(sub,-1,say(lang,Phrase::SameName));
                    else if(shown)add(sub,-1,say(lang,Phrase::PaintedByPreview),ruleSquare(*shown));
                    else add(sub,-1,say(lang,Phrase::NoColour));
                    add(sub,PaintLast,paintLast(Phrase::PaintLast,L""),square(d.last));
                    add(sub,-1,say(lang,Phrase::PaintAnother),nullptr,palette);
                    line(sub);
                    add(sub,NewRule,say(lang,Phrase::NewRule));
                }
            }else{ // e: several
                const std::wstring n=std::to_wstring(paths.size());
                size_t painted=0;
                for(auto& p:paths){const int at=menuItem(d,p);if(at>=0 && !d.items[at].skip)++painted;}
                const std::wstring k=std::to_wstring(painted);
                add(sub,-1,say(lang,Phrase::Selected,{{L"n",n}}));
                add(sub,PaintLast,paintLast(Phrase::PaintAllLast,n),square(d.last));
                add(sub,-1,say(lang,Phrase::PaintAllAnother,{{L"n",n}}),nullptr,palette);
                if(painted)add(sub,RemoveDirect,say(lang,painted==1?Phrase::RemoveDirectSome_one:Phrase::RemoveDirectSome,{{L"n",k}}));
                add(sub,Skip,say(lang,Phrase::SkipAll,{{L"n",n}}));
            }
            line(sub);
            add(sub,OpenSettings,settings);
            MENUITEMINFOW top{sizeof top};
            top.fMask=MIIM_STRING|MIIM_SUBMENU;top.dwTypeData=const_cast<wchar_t*>(L"FileTint");top.hSubMenu=sub;
            // an entry that could not be put in, or more commands than the ids given: no menu
            if(failed || static_cast<UINT>(highest)>lastId-first){drop();return failed?E_FAIL:MAKE_HRESULT(SEVERITY_SUCCESS,0,0);}
            if(!InsertMenuItemW(menu,index,TRUE,&top)){drop();return E_FAIL;}
            // the highest command offset used, plus one
            return MAKE_HRESULT(SEVERITY_SUCCESS,0,static_cast<USHORT>(highest+1));
        }catch(...){drop();return E_FAIL;}
    }
    HRESULT STDMETHODCALLTYPE InvokeCommand(CMINVOKECOMMANDINFO* info)override{
        if(!info)return E_INVALIDARG;
        // a verb by name (ANSI, or Unicode in the longer form) is another handler's
        if(!IS_INTRESOURCE(info->lpVerb))return E_FAIL;
        if(info->cbSize>=sizeof(CMINVOKECOMMANDINFOEX) && (info->fMask&CMIC_MASK_UNICODE) &&
           !IS_INTRESOURCE(reinterpret_cast<CMINVOKECOMMANDINFOEX*>(info)->lpVerbW))return E_FAIL;
        int command=LOWORD(info->lpVerb);
        if(!folder.empty()){if(static_cast<size_t>(command)>=background.size())return E_FAIL;command=background[command];}
        if(command>=CommandCount || !offered[command] || (paths.empty() && folder.empty()))return E_FAIL;
        // a failure the user was told of (ERROR_CANCELLED) asks the caller for no message of its own
        const bool ui=!(info->fMask&CMIC_MASK_FLAG_NO_UI);
        const HRESULT told=ui?HRESULT_FROM_WIN32(ERROR_CANCELLED):E_FAIL;
        try{
            // the folder goes without a trailing backslash ("D:" for D:\), which would take the closing quote with it
            const std::wstring first=L"\""+(folder.empty()?paths[0]:folder)+L"\"";
            if(command==NewRuleHere)return openSettings(info->hwnd,L"/newrulein "+first,ui)?S_OK:told;
            if(command==Exclude || command==Include){
                int tooMany=0;
                if(!exclude(command==Include,&tooMany)){if(ui)showError(info->hwnd,tooMany,lang,true);return told;}
                return S_OK;
            }
            if(command==NewRule)return openSettings(info->hwnd,L"/newrule "+first,ui)?S_OK:told;
            if(command==OpenSettings)return openSettings(info->hwnd,L"/show "+first,ui)?S_OK:told;
            if(command==EditRule)return openSettings(info->hwnd,L"/rule "+std::to_wstring(ruleSection),ui)?S_OK:told;
            COLORREF colour=0;
            if(command>=Colour1 && command<Colour1+6){
                if(static_cast<size_t>(command-Colour1)>=colours.size())return E_FAIL;
                colour=colours[command-Colour1];
            }else if(command!=Skip && command!=RemoveDirect)colour=lastShown; // the colour the menu named
            int tooMany=0;
            if(!change(command,colour,&tooMany)){if(ui)showError(info->hwnd,tooMany,lang);return told;}
            if(command==MoreColours)return openSettings(info->hwnd,L"/color "+first,ui)?S_OK:told;
            return S_OK;
        }catch(...){return E_FAIL;}
    }
    HRESULT STDMETHODCALLTYPE GetCommandString(UINT_PTR,UINT,UINT*,LPSTR,UINT)override{return E_NOTIMPL;}
};
class Factory final:public IClassFactory{
    const bool menu; // makes the File Explorer menu's handler, else the helper object
public:
    explicit Factory(bool forMenu):menu(forMenu){}
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id,void**out)override{
        *out=nullptr;if(id!=IID_IUnknown&&id!=IID_IClassFactory)return E_NOINTERFACE;*out=this;AddRef();return S_OK;
    }
    // static: a reference held to it keeps the DLL loaded (DllCanUnloadNow)
    ULONG STDMETHODCALLTYPE AddRef()override{InterlockedIncrement(&locks);return 2;}
    ULONG STDMETHODCALLTYPE Release()override{InterlockedDecrement(&locks);return 1;}
    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer,REFIID id,void**out)override{
        if(!out)return E_POINTER;
        *out=nullptr;
        if(outer)return CLASS_E_NOAGGREGATION;
        try{
            if(menu){auto c=new MenuHandler;auto hr=c->QueryInterface(id,out);c->Release();return hr;}
            auto c=new Loader;auto hr=c->QueryInterface(id,out);c->Release();return hr;
        }catch(...){return E_OUTOFMEMORY;}
    }
    HRESULT STDMETHODCALLTYPE LockServer(BOOL lock)override{if(lock)InterlockedIncrement(&locks);else InterlockedDecrement(&locks);return S_OK;}
};
STDAPI DllGetClassObject(REFCLSID id,REFIID iid,void**out){
    static Factory helper(false),menu(true);
    if(id==FileTintClsid)return helper.QueryInterface(iid,out);
    if(id==MenuClsid)return menu.QueryInterface(iid,out);
    return CLASS_E_CLASSNOTAVAILABLE;
}
STDAPI DllCanUnloadNow(){return locks?S_FALSE:S_OK;}
