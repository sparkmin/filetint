using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

[assembly: AssemblyTitle("FileTint Setup")]
[assembly: AssemblyProduct("FileTint")]
[assembly: AssemblyCompany("FileTint contributors")]
[assembly: AssemblyCopyright("Copyright (c) 2026 FileTint contributors")]
[assembly: AssemblyVersion("0.1.0.0")]
[assembly: AssemblyFileVersion("0.1.0.0")]

// FileTint Setup installs FileTint for every user of this PC and removes it again. The Explorer helper DLL, the
// settings app and the licence files travel inside this exe as resources. It registers the DLL as a Browser Helper
// Object (the same keys the automatic tests write) and as File Explorer's right-click menu (under "Show more options"),
// adds a Start menu shortcut and an entry in the Windows app list.
// File Explorer keeps the DLL loaded once a folder window used it. While it does, an update leaves the new DLL beside
// the old one to take its place at the next restart, and a removal moves the old one aside to be deleted then; the
// user can instead restart File Explorer now.
//   FileTint-Setup.exe                      install or update, with a window
//   FileTint-Setup.exe /uninstall           remove (the app list runs this)
//   /quiet                                  no window; exit code 0 done, 3010 finishing later, 1 error, 2 unsupported
//   /restart-explorer  /remove-rules  /log:<path>  /lang:<code> (a language there are words for, such as en or ko,
//                                           instead of the Windows display language)
internal static class Product {
    public const string Version="0.1.0";
    public const string Clsid="{DB8575E6-4BA4-4121-B1AE-324F867923A1}";
    public const string ClsidKey=@"Software\Classes\CLSID\"+Clsid;
    public const string BhoKey=@"Software\Microsoft\Windows\CurrentVersion\Explorer\Browser Helper Objects\"+Clsid;
    // the same DLL's right-click menu, for files and folders
    public const string MenuClsid="{C22C7FC2-E8D7-44DD-B590-F97D8D9E4EED}";
    public const string MenuClsidKey=@"Software\Classes\CLSID\"+MenuClsid;
    public const string MenuKey=@"Software\Classes\AllFilesystemObjects\shellex\ContextMenuHandlers\FileTint";
    // and for the empty space of a folder
    public const string FolderMenuKey=@"Software\Classes\Directory\Background\shellex\ContextMenuHandlers\FileTint";
    public const string UninstallKey=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\FileTint";
    // resource name = file name in the install folder
    public static readonly string[] Payload={"FileTint.dll","FileTint.Settings.exe","LICENSE.txt","THIRD-PARTY-NOTICES.md","DOTNET-THIRD-PARTY-NOTICES.txt"};
    // (asked of Windows: environment variables are the user's to change, and this writes there with administrator rights)
    public static readonly string Dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"FileTint");
    public static string DllPath{get{return Path.Combine(Dir,"FileTint.dll");}}
    public static string SettingsPath{get{return Path.Combine(Dir,"FileTint.Settings.exe");}}
    public static string SetupPath{get{return Path.Combine(Dir,"FileTint-Setup.exe");}}
    public static string RulesDir{get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FileTint");}}
    // "My rules" are those of the user signed in to this session. A standard user who elevates with an administrator's
    // account runs this as that administrator, whose folders and registry are not the ones meant. null: the
    // user this runs as (or nobody is signed in to this session, as under a deployment service)
    public static string SessionSid(){
        string user=Native.SessionInfo(5),domain=Native.SessionInfo(7); // WTSUserName, WTSDomainName
        if(user.Length==0)return null;
        string sid=new NTAccount(domain,user).Translate(typeof(SecurityIdentifier)).Value;
        return sid==WindowsIdentity.GetCurrent().User.Value?null:sid;
    }
    // Another user's rules folder, under the profile folder Windows keeps for them, which only administrators can change:
    // that user's own settings must not choose what this deletes with administrator rights.
    public static string RulesDirOf(string sid){return Path.Combine(ProfileOf(sid),RulesInProfile);}
    public const string RulesInProfile=@"AppData\Local\FileTint";
    public static string ProfileOf(string sid){
        using(RegistryKey hk=Machine())using(RegistryKey k=hk.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\"+sid))return (string)k.GetValue("ProfileImagePath");
    }
    public static byte[] Resource(string name){
        using(Stream s=Assembly.GetExecutingAssembly().GetManifestResourceStream(name)){
            if(s==null)throw new InvalidOperationException("This setup file is missing "+name+".");
            var m=new MemoryStream();s.CopyTo(m);return m.ToArray();
        }
    }
    public static RegistryKey Machine(){ return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64); }
}

// The words in the Windows display language, from strings\<code>.json, which travel inside this exe as
// Strings.<code>.json (build.ps1); English when there is no file for the language, and for a text its file lacks. A
// Windows in Traditional Chinese gets English: zh.json is in Simplified.
internal static class Text {
    // the languages there are words for
    static readonly string[] Languages=Array.ConvertAll(Array.FindAll(Assembly.GetExecutingAssembly().GetManifestResourceNames(),n=>n.StartsWith("Strings.") && n.EndsWith(".json")),n=>n.Substring(8,n.Length-13));
    public static string Language=WindowsLanguage();
    static string WindowsLanguage(){
        for(CultureInfo c=CultureInfo.CurrentUICulture;c.Name.Length>0;c=c.Parent)if(c.Name=="zh-Hant")return "en";
        return Pick(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
    }
    // a language there are words for as it is, anything else en
    public static string Pick(string code){ return Array.IndexOf(Languages,code)>=0?code:"en"; }
    static readonly object gate=new object();
    static string wordsOf;
    static Dictionary<string,object> english,words;
    static Dictionary<string,object> Load(string language){
        // without a byte order mark, which the reader takes for text
        return (Dictionary<string,object>)new JavaScriptSerializer().DeserializeObject(Encoding.UTF8.GetString(Product.Resource("Strings."+language+".json")).TrimStart('﻿'));
    }
    // the text for key, each {name} in it replaced by the value that follows that name in values
    public static string T(string key,params object[] values){
        string text;
        lock(gate){
            if(english==null)english=Load("en");
            if(wordsOf!=Language){words=Load(Language);wordsOf=Language;}
            object found;
            text=words.TryGetValue(key,out found) || english.TryGetValue(key,out found)?(string)found:key;
        }
        return Regex.Replace(text,@"\{(\w+)\}",m=>{
            for(int i=0;i+1<values.Length;i+=2)if((string)values[i]==m.Groups[1].Value)return Convert.ToString(values[i+1],CultureInfo.InvariantCulture);
            return m.Value;
        });
    }
    public static string ShortcutName{get{return T("Setup.ShortcutName");}}
    // the Start menu shortcut's name in each language, for an uninstall to find it whichever language installed it
    public static List<string> ShortcutNames(){
        var names=new List<string>();
        object name;
        foreach(string language in Languages)if(Load(language).TryGetValue("Setup.ShortcutName",out name))names.Add((string)name);
        return names;
    }
}

internal static class Log {
    // TEMP is the user's, and this writes with administrator rights: a name nobody can put a link under beforehand, and the
    // file stays open, so nothing can take its place
    public static string Path=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"FileTint-Setup-"+Guid.NewGuid().ToString("N")+".log");
    static StreamWriter file;
    public static void Line(string s){
        try{
            if(file==null)file=new StreamWriter(new FileStream(Path,FileMode.Append,FileAccess.Write,FileShare.Read),Encoding.UTF8){AutoFlush=true};
            file.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ")+s);
        }catch(Exception){}
    }
}

internal static class Native {
    public const int DelayUntilReboot=4, ReplaceExisting=1;
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)] public static extern bool MoveFileEx(string from,string to,int flags);
    [DllImport("kernel32",SetLastError=true)] static extern bool IsWow64Process2(IntPtr process,out ushort processMachine,out ushort nativeMachine);
    [DllImport("kernel32")] static extern IntPtr GetCurrentProcess();
    [DllImport("user32",CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string cls,string title);
    [DllImport("kernel32")] public static extern bool SetDefaultDllDirectories(int flags);
    public const int System32Only=0x800;
    [DllImport("shell32")] static extern void SHChangeNotify(int eventId,uint flags,IntPtr item1,IntPtr item2);
    [DllImport("wtsapi32",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool WTSQuerySessionInformation(IntPtr server,int session,int infoClass,out IntPtr buffer,out int bytes);
    [DllImport("wtsapi32")] static extern void WTSFreeMemory(IntPtr memory);
    // a fact of this session (-1) on this PC (0), as text ("" for the user of a session nobody is signed in to)
    public static string SessionInfo(int infoClass){
        IntPtr b;int n;
        if(!WTSQuerySessionInformation(IntPtr.Zero,-1,infoClass,out b,out n))throw new Win32Exception();
        try{return Marshal.PtrToStringUni(b)??"";}finally{WTSFreeMemory(b);}
    }
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)] static extern SafeFileHandle CreateFile(string path,int access,int share,IntPtr security,int create,int flags,IntPtr template);
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)] static extern int GetFinalPathNameByHandle(SafeFileHandle file,StringBuilder path,int length,int flags);
    [DllImport("kernel32",SetLastError=true)] static extern bool SetFileInformationByHandle(SafeFileHandle file,int infoClass,ref int info,int size);
    // an existing file or folder, shared with everyone; flags: FILE_FLAG_BACKUP_SEMANTICS (0x02000000) opens folders too,
    // FILE_FLAG_OPEN_REPARSE_POINT (0x00200000) a link itself
    static SafeFileHandle Open(string path,int access,int flags){
        SafeFileHandle h=CreateFile(path,access,7,IntPtr.Zero,3,flags,IntPtr.Zero);
        if(h.IsInvalid)throw new Win32Exception();
        return h;
    }
    static string RealPath(SafeFileHandle file){
        var b=new StringBuilder(32768);
        if(GetFinalPathNameByHandle(file,b,b.Capacity,0)==0)throw new Win32Exception();
        return b.ToString();
    }
    // where a folder really is, with every link followed ("\\?\C:\...")
    public static string RealPath(string folder){using(SafeFileHandle h=Open(folder,0,0x02000000))return RealPath(h);}
    // Deletes the file or the empty folder at path, unless a link on the way leads elsewhere than real (false). What was
    // opened is what is checked and what is deleted, so a link put in between changes nothing.
    public static bool DeleteAt(string path,string real){
        using(SafeFileHandle h=Open(path,0x00010000,0x02200000)){ // DELETE
            if(!String.Equals(RealPath(h),real,StringComparison.OrdinalIgnoreCase))return false;
            int how=3; // FILE_DISPOSITION_DELETE | FILE_DISPOSITION_POSIX_SEMANTICS (the name goes at once), as File.Delete does
            if(!SetFileInformationByHandle(h,21,ref how,4))throw new Win32Exception(); // FileDispositionInfoEx
            return true;
        }
    }
    // File Explorer windows that are open read the menu handlers again (SHCNE_ASSOCCHANGED)
    public static void HandlersChanged(){SHChangeNotify(0x08000000,0,IntPtr.Zero,IntPtr.Zero);}
    public static string NativeMachine(){
        try{
            ushort p,n;
            if(IsWow64Process2(GetCurrentProcess(),out p,out n))return n==0xAA64?"ARM64":n==0x8664?"x64":n==0x14C?"x86":"0x"+n.ToString("X4");
        }catch(EntryPointNotFoundException){}
        return Environment.Is64BitOperatingSystem?"x64":"x86";
    }
}

internal sealed class Engine {
    public bool RestartExplorer, RemoveRules;
    // set by Uninstall: the rules folder is a link to another folder or lies behind one, so it was left
    public bool RulesLeft;
    public bool Deferred; // something is left for the next sign-in or restart

    public static string InstalledVersion(){
        using(RegistryKey hk=Product.Machine())using(RegistryKey k=hk.OpenSubKey(Product.UninstallKey)){
            return k==null?null:k.GetValue("DisplayVersion") as string;
        }
    }
    // Explorer processes in this session that have a module from the install folder loaded
    public static List<Process> Holders(){
        var list=new List<Process>();
        int session=Process.GetCurrentProcess().SessionId;
        string prefix=Product.Dir+"\\";
        foreach(Process p in Process.GetProcessesByName("explorer")){
            try{
                if(p.SessionId!=session)continue;
                foreach(ProcessModule m in p.Modules){
                    if(m.FileName.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)){list.Add(p);break;}
                }
            }catch(Exception e){Log.Line("could not read the modules of explorer "+p.Id+": "+e.Message);}
        }
        return list;
    }
    public static long PayloadBytes(){
        long n=new FileInfo(Assembly.GetExecutingAssembly().Location).Length;
        foreach(string name in Product.Payload)n+=Product.Resource(name).Length;
        return n;
    }

    public void Install(){
        Log.Line("install "+Product.Version+" into "+Product.Dir+(RestartExplorer?", restarting File Explorer":""));
        if(RestartExplorer)StopExplorers();
        // While File Explorer holds the DLL, a new file under the same name would load as a second copy next to the
        // old one in new windows. So the new DLL waits beside it and takes its place when the PC restarts.
        bool held=Holders().Count>0;
        Directory.CreateDirectory(Product.Dir);
        foreach(string name in Product.Payload){
            string path=Path.Combine(Product.Dir,name);
            if(name!="FileTint.dll"){Place(path,Product.Resource(name));continue;}
            string staged=null;
            if(held)staged=Stage(path,Product.Resource(name));
            else Place(path,Product.Resource(name));
            // A DLL staged by an earlier update still waits to replace FileTint.dll at the next restart, which would put
            // that older copy over the one placed now. Without its file that replacement does nothing. Only right after
            // the new DLL is in place or staged: if that fails, the earlier update still finishes at the restart.
            foreach(string f in Directory.GetFiles(Product.Dir,"FileTint.dll.*.new")){
                if(f==staged || !Regex.IsMatch(Path.GetFileName(f),@"^FileTint\.dll\.\d+\.new$"))continue;
                File.Delete(f);Log.Line("deleted "+f+", staged by an earlier update");
            }
        }
        string self=Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
        if(!String.Equals(self,Path.GetFullPath(Product.SetupPath),StringComparison.OrdinalIgnoreCase))Place(Product.SetupPath,File.ReadAllBytes(self));
        using(RegistryKey hk=Product.Machine()){
            using(RegistryKey k=hk.CreateSubKey(Product.ClsidKey))k.SetValue("","FileTint");
            using(RegistryKey k=hk.CreateSubKey(Product.ClsidKey+@"\InprocServer32")){k.SetValue("",Product.DllPath);k.SetValue("ThreadingModel","Apartment");}
            using(RegistryKey k=hk.CreateSubKey(Product.BhoKey))k.SetValue("","FileTint");
            Log.Line("registered "+Product.Clsid+" -> "+Product.DllPath);
            using(RegistryKey k=hk.CreateSubKey(Product.MenuClsidKey))k.SetValue("","FileTint menu");
            using(RegistryKey k=hk.CreateSubKey(Product.MenuClsidKey+@"\InprocServer32")){k.SetValue("",Product.DllPath);k.SetValue("ThreadingModel","Apartment");}
            using(RegistryKey k=hk.CreateSubKey(Product.MenuKey))k.SetValue("",Product.MenuClsid);
            using(RegistryKey k=hk.CreateSubKey(Product.FolderMenuKey))k.SetValue("",Product.MenuClsid);
            Log.Line("registered the menu "+Product.MenuClsid+" -> "+Product.DllPath);
            string shortcut=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),Text.ShortcutName+".lnk");
            // One of someone else's under this name stays, and FileTint adds none. Then FileTint's shortcut under another
            // language's name (the display language changed since the last install) goes
            string noted=null;
            using(RegistryKey k=hk.OpenSubKey(Product.UninstallKey))if(k!=null)noted=k.GetValue("Shortcut") as string;
            bool theirs=File.Exists(shortcut) && !OurShortcut(shortcut);
            if(theirs)Log.Line("left "+shortcut+": not FileTint's, or not readable");else Shortcut(shortcut);
            foreach(string s in Shortcuts(noted))if(!String.Equals(s,shortcut,StringComparison.OrdinalIgnoreCase))RemoveShortcut(s);
            using(RegistryKey k=hk.CreateSubKey(Product.UninstallKey)){
                k.SetValue("DisplayName","FileTint");
                k.SetValue("DisplayVersion",Product.Version);
                k.SetValue("Publisher","FileTint contributors");
                k.SetValue("InstallLocation",Product.Dir);
                k.SetValue("DisplayIcon",Product.SettingsPath+",0");
                k.SetValue("UninstallString","\""+Product.SetupPath+"\" /uninstall");
                k.SetValue("QuietUninstallString","\""+Product.SetupPath+"\" /uninstall /quiet");
                k.SetValue("NoModify",1,RegistryValueKind.DWord);
                k.SetValue("NoRepair",1,RegistryValueKind.DWord);
                k.SetValue("EstimatedSize",(int)(PayloadBytes()/1024),RegistryValueKind.DWord);
                k.SetValue("InstallDate",DateTime.Now.ToString("yyyyMMdd"));
                if(!theirs)k.SetValue("Shortcut",shortcut);else k.DeleteValue("Shortcut",false);
            }
            Log.Line("added the app list entry");
        }
        Native.HandlersChanged();
        Log.Line("result="+(Deferred?"deferred":"done"));
    }

    // What FileTint puts in the install folder: the files it installs, each also with .<ticks>.part (still being
    // written), the DLL with .<ticks>.new (waiting for the restart), and any of those with .<ticks>.old (set aside while
    // in use). Only those go at a removal: anything else there was put by someone else.
    static readonly Regex InstalledFile=new Regex("^(("+String.Join("|",Array.ConvertAll(Product.Payload,Regex.Escape))+"|"+Regex.Escape(Path.GetFileName(Product.SetupPath))+@")(\.[0-9]+\.part)?|"+Regex.Escape(Path.GetFileName(Product.DllPath))+@"\.[0-9]+\.new)(\.[0-9]+\.old)?$",RegexOptions.IgnoreCase);
    public void Uninstall(){
        Log.Line("uninstall from "+Product.Dir+(RestartExplorer?", restarting File Explorer":"")+(RemoveRules?", removing the rules":""));
        // the signed-in user's, found before anything is removed
        string sid=RemoveRules?Product.SessionSid():null,rulesDir=!RemoveRules?null:sid==null?Product.RulesDir:Product.RulesDirOf(sid);
        string shortcut=null;
        using(RegistryKey hk=Product.Machine()){
            using(RegistryKey k=hk.OpenSubKey(Product.UninstallKey))if(k!=null)shortcut=k.GetValue("Shortcut") as string;
            hk.DeleteSubKeyTree(Product.BhoKey,false);
            hk.DeleteSubKeyTree(Product.ClsidKey,false);
            hk.DeleteSubKeyTree(Product.MenuKey,false);
            hk.DeleteSubKeyTree(Product.FolderMenuKey,false);
            hk.DeleteSubKeyTree(Product.MenuClsidKey,false);
        }
        Log.Line("unregistered "+Product.Clsid+" and the menu "+Product.MenuClsid);
        Native.HandlersChanged();
        if(RestartExplorer)StopExplorers();
        // The rules before the program's files: if one cannot be deleted, this ends here, and the app list entry and this
        // program are still there to try again with.
        if(RemoveRules)RulesLeft=!RemoveRulesDir(rulesDir,Product.ProfileOf(sid??WindowsIdentity.GetCurrent().User.Value));
        // the user's FileTint settings in the registry (the diagnostic log folder) go with the rules
        if(RemoveRules){
            (sid==null?Registry.CurrentUser:Registry.Users).DeleteSubKeyTree((sid==null?"":sid+"\\")+@"Software\FileTint",false);
            Log.Line((sid==null?"deleted HKEY_CURRENT_USER":@"deleted HKEY_USERS\"+sid)+@"\Software\FileTint");
        }
        foreach(string s in Shortcuts(shortcut))RemoveShortcut(s);
        if(Directory.Exists(Product.Dir)){
            bool others=false;
            foreach(string f in Directory.GetFiles(Product.Dir)){
                if(!InstalledFile.IsMatch(Path.GetFileName(f))){others=true;Log.Line("left "+f+": not a file FileTint installs");continue;}
                try{File.Delete(f);Log.Line("deleted "+f);}
                catch(Exception e){
                    if(!(e is IOException || e is UnauthorizedAccessException))throw;
                    if(f.EndsWith(".old",StringComparison.OrdinalIgnoreCase)){Deferred=true;Log.Line("still in use, already set to go at the next restart: "+f);}
                    else if(!MovedOut(f))DeleteLater(f,Aside(f));
                }
            }
            if(others)Log.Line("left "+Product.Dir+": it holds files FileTint does not install");
            else try{Directory.Delete(Product.Dir);Log.Line("deleted "+Product.Dir);}
            catch(IOException){
                Deferred=true;
                if(Native.MoveFileEx(Product.Dir,null,Native.DelayUntilReboot))Log.Line(Product.Dir+" goes at the next restart");
                else Log.Line("could not set "+Product.Dir+" to go at the next restart: "+Marshal.GetLastWin32Error());
            }
        }
        using(RegistryKey hk=Product.Machine())hk.DeleteSubKeyTree(Product.UninstallKey,false);
        Log.Line("removed the app list entry");
        Log.Line("result="+(Deferred?"deferred":"done"));
    }

    // Write a file: the bytes go to a file of their own first and take the name only once all are written, so a write
    // that fails (a full disk) leaves the old file whole. When the old one is in use (Explorer holds the DLL, the
    // settings app is open), rename it, give the new one the name, and only then set the renamed one to be deleted at
    // the next restart; if the new one cannot take the name, the old one gets it back.
    void Place(string path,byte[] bytes){
        string part=path+"."+DateTime.Now.Ticks+".part";
        try{
            File.WriteAllBytes(part,bytes);
            if(!Native.MoveFileEx(part,path,Native.ReplaceExisting)){
                int error=Marshal.GetLastWin32Error();
                // 5 access denied, 32 sharing violation: the old file is in use
                if((error!=5 && error!=32) || !File.Exists(path))throw new IOException("Could not put "+part+" in place of "+path+" (error "+error+").");
                Log.Line("in use: "+path+" (error "+error+")");
                string aside=Aside(path);
                try{File.Move(part,path);}
                catch(Exception){File.Move(aside,path);throw;}
                DeleteLater(path,aside);
            }
        }catch(Exception){File.Delete(part);throw;}
        Log.Line("wrote "+path);
    }
    // The rules folder holds only what FileTint writes there: rules.ini, preview.ini and the temporary files written beside
    // them before they take the name (the settings app's <guid>.tmp, the menu's <16 hex digits>.menu.tmp). Only those
    // go, one by one, then the folder if that leaves it empty. This runs with administrator rights in a folder its user
    // controls, so each goes only where it belongs, in the user's profile: a link on the way could lead elsewhere. (The
    // profile folder itself is Windows' and administrators' to place, so a link there is followed.)
    static readonly Regex OwnFile=new Regex(@"^(rules\.ini|preview\.ini|[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\.tmp|[0-9a-f]{16}\.menu\.tmp)$",RegexOptions.IgnoreCase);
    // false: the folder is a link or lies behind one, left as it is
    static bool RemoveRulesDir(string dir,string profile){
        if(!Directory.Exists(dir))return true;
        string real=Path.Combine(Native.RealPath(profile),Product.RulesInProfile);
        bool linked=(File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0;
        if(!linked)foreach(string f in Directory.GetFiles(dir)){
            string name=Path.GetFileName(f);
            if(!OwnFile.IsMatch(name))continue;
            if(!Native.DeleteAt(f,Path.Combine(real,name))){linked=true;break;}
            Log.Line("deleted "+f);
        }
        try{
            if(!linked && Native.DeleteAt(dir,real)){Log.Line("deleted "+dir);return true;}
        }catch(Win32Exception e){Log.Line("left "+dir+": "+(e.NativeErrorCode==145?"it holds files FileTint did not write":e.Message));return true;} // ERROR_DIR_NOT_EMPTY
        Log.Line("left "+dir+": it is a link to another folder, or lies behind one");
        return false;
    }
    // This program, removing itself from the install folder: a running exe cannot be deleted, but it can be moved to another
    // folder of its drive. It waits for the next restart in Windows' temporary folder, still with the rights it had here
    // (only administrators can change it). false: not this program, or it could not be moved.
    static bool MovedOut(string path){
        if(!String.Equals(path,Path.GetFullPath(Assembly.GetExecutingAssembly().Location),StringComparison.OrdinalIgnoreCase))return false;
        string to=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),@"Temp\FileTint-Uninstall-"+Guid.NewGuid().ToString("N")+".exe");
        if(!Native.MoveFileEx(path,to,0)){Log.Line("could not move "+path+" to "+to+": "+Marshal.GetLastWin32Error());return false;}
        if(Native.MoveFileEx(to,null,Native.DelayUntilReboot))Log.Line("moved this program to "+to+", deleted at the next restart");
        else Log.Line("moved this program to "+to+", but could not set it to go at the next restart: "+Marshal.GetLastWin32Error());
        return true;
    }
    // the name it waits under
    string Stage(string path,byte[] bytes){
        string staged=path+"."+DateTime.Now.Ticks+".new";
        File.WriteAllBytes(staged,bytes);
        Deferred=true;
        if(Native.MoveFileEx(staged,path,Native.DelayUntilReboot|Native.ReplaceExisting))Log.Line("File Explorer holds "+path+"; wrote "+staged+", which replaces it at the next restart");
        else throw new IOException("Could not set "+staged+" to replace "+path+" at the next restart (error "+Marshal.GetLastWin32Error()+").");
        return staged;
    }
    // a file in use, renamed out of the way: the name it has now
    static string Aside(string path){
        string aside=path+"."+DateTime.Now.Ticks+".old";
        File.Move(path,aside);
        return aside;
    }
    void DeleteLater(string path,string aside){
        Deferred=true;
        if(Native.MoveFileEx(aside,null,Native.DelayUntilReboot))Log.Line("moved "+path+" to "+aside+", deleted at the next restart");
        else Log.Line("moved "+path+" to "+aside+", but could not set it to go at the next restart: "+Marshal.GetLastWin32Error());
    }

    // End the Explorer processes that hold the DLL. Windows starts the shell again by itself, with the user's normal
    // rights; starting explorer.exe from this elevated process would give it administrator rights. Where Windows is set
    // not to start it again, they stay, and FileTint finishes later.
    void StopExplorers(){
        List<Process> holders=Holders();
        if(holders.Count==0){Log.Line("no File Explorer process holds FileTint");return;}
        using(RegistryKey hk=Product.Machine())using(RegistryKey k=hk.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon")){
            if(k!=null && 0.Equals(k.GetValue("AutoRestartShell"))){Log.Line("File Explorer stays: Windows is set not to start it again (AutoRestartShell)");return;}
        }
        foreach(Process p in holders){
            try{Log.Line("ending explorer "+p.Id);p.Kill();p.WaitForExit(5000);}
            catch(Exception e){Log.Line("could not end explorer "+p.Id+": "+e.Message);}
        }
        for(int i=0;i<150;i++){
            if(Native.FindWindow("Shell_TrayWnd",null)!=IntPtr.Zero){Log.Line("the shell is back");return;}
            Thread.Sleep(100);
        }
        Log.Line("the shell did not come back within 15 s");
    }

    static void Shortcut(string path){
        var link=(IShellLinkW)new ShellLink();
        try{
            if(File.Exists(path))((IPersistFile)link).Load(path,0); // FileTint's from before: what the user added to it (a hotkey) stays
            link.SetPath(Product.SettingsPath);
            link.SetWorkingDirectory(Product.Dir);
            link.SetDescription(Text.T("Setup.ShortcutDescription"));
            ((IPersistFile)link).Save(path,true);
        }finally{Marshal.FinalReleaseComObject(link);}
        Log.Line("created "+path);
    }
    // the shortcut an install noted (a .lnk in the Start menu's folder, spelled out in full; a path that is not valid is
    // passed over), and one under each language's name
    static List<string> Shortcuts(string noted){
        string programs=Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
        var list=new List<string>();
        try{if(!String.IsNullOrEmpty(noted))noted=Path.GetFullPath(noted);}catch(Exception){noted=null;}
        if(!String.IsNullOrEmpty(noted) && noted.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase) &&
           String.Equals(Path.GetDirectoryName(noted),programs,StringComparison.OrdinalIgnoreCase))list.Add(noted);
        foreach(string name in Text.ShortcutNames()){
            string s=Path.Combine(programs,name+".lnk");
            if(!list.Exists(x=>String.Equals(x,s,StringComparison.OrdinalIgnoreCase)))list.Add(s);
        }
        return list;
    }
    // one that cannot be deleted stays, and the install or removal goes on
    static void RemoveShortcut(string path){
        if(!File.Exists(path))return;
        if(!OurShortcut(path)){Log.Line("left "+path+": not FileTint's, or not readable");return;}
        try{File.Delete(path);Log.Line("deleted "+path);}
        catch(Exception e){
            if(!(e is IOException || e is UnauthorizedAccessException))throw;
            Log.Line("could not delete "+path+": "+e.Message);
        }
    }
    // FileTint's: it opens the settings app where FileTint installs it. One that cannot be read counts as someone else's
    internal static bool OurShortcut(string path){
        IShellLinkW link=null;
        try{
            link=(IShellLinkW)new ShellLink();
            ((IPersistFile)link).Load(path,0);
            var target=new StringBuilder(1024);
            link.GetPath(target,target.Capacity,IntPtr.Zero,0);
            return String.Equals(target.ToString(),Product.SettingsPath,StringComparison.OrdinalIgnoreCase);
        }catch(Exception e){
            Log.Line("could not read "+path+": "+e.Message);
            return false;
        }finally{if(link!=null)Marshal.FinalReleaseComObject(link);}
    }
}

// Windows' shortcut object, by its Unicode interface. Not WScript.Shell: that one puts a shortcut's name in the system's
// code page, so a name with letters the page lacks fails (Chinese on a system set to English) or is written with others.
[ComImport,Guid("00021401-0000-0000-C000-000000000046")] internal class ShellLink {}
[ComImport,Guid("000214F9-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellLinkW {
    void GetPath([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder file,int max,IntPtr data,uint flags);
    void GetIDList(out IntPtr list);
    void SetIDList(IntPtr list);
    void GetDescription([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder text,int max);
    void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
    void GetWorkingDirectory([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir,int max);
    void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
    void GetArguments([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments,int max);
    void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
    void GetHotkey(out short key);
    void SetHotkey(short key);
    void GetShowCmd(out int show);
    void SetShowCmd(int show);
    void GetIconLocation([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder file,int max,out int index);
    void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string file,int index);
    void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path,uint reserved);
    void Resolve(IntPtr window,uint flags);
    void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
}

internal static class Program {
    // Windows looks for a DLL in the program's own folder first. This runs with administrator rights from the download
    // folder, where anyone's dwmapi.dll could wait, so from here on only System32 counts. Run is a method of its own
    // because compiling it already loads WPF.
    [STAThread]
    static int Main(string[] args){
        Native.SetDefaultDllDirectories(Native.System32Only);
        return Run(args);
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Run(string[] args){
        var a=new List<string>();
        foreach(string s in args){
            if(s.StartsWith("/log:",StringComparison.OrdinalIgnoreCase))Log.Path=s.Substring(5);
            else if(s.StartsWith("/lang:",StringComparison.OrdinalIgnoreCase))Text.Language=Text.Pick(s.Substring(6).ToLowerInvariant());
            else a.Add(s.ToLowerInvariant());
        }
        bool quiet=a.Contains("/quiet"), uninstall=a.Contains("/uninstall");
        Log.Line("FileTint Setup "+Product.Version+" "+String.Join(" ",args));
        try{
            var engine=new Engine{RestartExplorer=a.Contains("/restart-explorer"),RemoveRules=a.Contains("/remove-rules")};
            string why=uninstall?null:Unsupported();
            if(quiet){
                if(why!=null){Log.Line("unsupported: "+why);return 2;}
                if(uninstall)engine.Uninstall();else engine.Install();
                return engine.Deferred?3010:0;
            }
            var app=new Application();
            var w=new SetupWindow(engine,uninstall,why);
            app.Run(w);
            return w.ExitCode;
        }catch(Exception e){
            Log.Line("error: "+e);
            if(!quiet)MessageBox.Show(e.Message,"FileTint",MessageBoxButton.OK,MessageBoxImage.Error);
            return 1;
        }
    }
    // null when this PC can run FileTint
    public static string Unsupported(){
        string machine=Native.NativeMachine();
        if(machine!="x64")return Text.T("Setup.NotX64","machine",machine);
        int build=0;
        using(RegistryKey hk=Product.Machine())using(RegistryKey k=hk.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion")){
            if(k!=null)Int32.TryParse(k.GetValue("CurrentBuildNumber","0") as string,out build);
        }
        if(build<22000)return Text.T("Setup.OldWindows","build",build);
        return null;
    }
}

internal sealed class SetupWindow : Window {
    readonly Engine engine;
    readonly bool uninstall;
    readonly string installed;
    readonly StackPanel body=new StackPanel{Margin=new Thickness(20,16,20,10)};
    readonly StackPanel buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(20,10,20,14)};
    RadioButton later, now;
    CheckBox rules;
    bool? hadRules; // whether the rules folder had rules.ini when the uninstall was asked (null: not found out)
    bool working;
    public int ExitCode=1602; // cancelled

    static readonly Brush Muted=new SolidColorBrush(Color.FromRgb(0x5F,0x5F,0x5F));
    static readonly Brush Good=new SolidColorBrush(Color.FromRgb(0x10,0x7C,0x10));
    static readonly Brush Bad=new SolidColorBrush(Color.FromRgb(0xC4,0x2B,0x1C));

    public SetupWindow(Engine engine,bool uninstall,string unsupported){
        this.engine=engine;this.uninstall=uninstall;installed=Engine.InstalledVersion();
        Title=Text.T(uninstall?"Setup.UninstallTitle":"Setup.InstallTitle");
        Width=480;SizeToContent=SizeToContent.Height;ResizeMode=ResizeMode.NoResize;WindowStartupLocation=WindowStartupLocation.CenterScreen;
        string font=Text.T("Font"); // the language's own, if it needs one
        FontFamily=new FontFamily(font.Length>0?font:"Segoe UI, Malgun Gothic");FontSize=13;
        var root=new DockPanel();
        var bar=new Border{BorderBrush=new SolidColorBrush(Color.FromRgb(0xE0,0xE0,0xE0)),BorderThickness=new Thickness(0,1,0,0),Child=buttons};
        DockPanel.SetDock(bar,Dock.Bottom);root.Children.Add(bar);root.Children.Add(body);
        Content=root;
        Closing+=delegate(object s,CancelEventArgs e){if(working)e.Cancel=true;};
        if(unsupported!=null)ShowUnsupported(unsupported);
        else if(uninstall)AskUninstall();
        else AskInstall();
    }

    void Clear(){body.Children.Clear();buttons.Children.Clear();later=null;now=null;rules=null;}
    void Heading(string s,Brush colour){body.Children.Add(new TextBlock{Text=s,FontSize=16,FontWeight=FontWeights.SemiBold,Foreground=colour??Brushes.Black,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)});}
    void Para(string s){body.Children.Add(new TextBlock{Text=s,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,6)});}
    void Note(string s){body.Children.Add(new TextBlock{Text=s,TextWrapping=TextWrapping.Wrap,Foreground=Muted,Margin=new Thickness(0,0,0,6)});}
    Button AddButton(string text,bool primary,Action click){
        var b=new Button{Content=text,MinWidth=90,Padding=new Thickness(12,4,12,4),Margin=new Thickness(8,0,0,0),IsDefault=primary};
        b.Click+=delegate{click();};
        buttons.Children.Add(b);
        return b;
    }
    static TextBlock Wrapped(string s){return new TextBlock{Text=s,TextWrapping=TextWrapping.Wrap};}
    // shown only while File Explorer holds the DLL: the default finishes at the next sign-in
    void TimingChoice(){
        if(Engine.Holders().Count==0)return;
        Para(Text.T("Setup.InUse"));
        later=new RadioButton{IsChecked=true,Margin=new Thickness(0,2,0,4),Content=Wrapped(Text.T(uninstall?"Setup.FinishAtSignIn":"Setup.FinishAtRestart"))};
        now=new RadioButton{Margin=new Thickness(0,0,0,8),Content=Wrapped(Text.T("Setup.RestartNow"))};
        body.Children.Add(later);body.Children.Add(now);
    }

    void AskInstall(){
        Clear();
        string v=Product.Version;
        bool fresh=installed==null, same=installed==v;
        Heading(Text.T(fresh?"Setup.WillInstall":same?"Setup.AlreadyInstalled":"Setup.WillUpdate","version",v,"installed",installed),null);
        if(fresh)Para(Text.T("Setup.About")); // what FileTint does, for someone who has not seen it yet
        string size=(Engine.PayloadBytes()/1048576.0).ToString("0.0",CultureInfo.InvariantCulture);
        Note(Text.T("Setup.Location","dir",Product.Dir,"size",size));
        if(fresh){
            Para(Text.T("Setup.RegisterHelper"));
            // someone else's shortcut under that name stays and FileTint adds none (Engine.Install): said so
            string shortcut=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),Text.ShortcutName+".lnk");
            Para(Text.T(File.Exists(shortcut) && !Engine.OurShortcut(shortcut)?"Setup.ShortcutTaken":"Setup.AddShortcut"));
            Para(Text.T("Setup.AddAppEntry"));
        }
        else Para(Text.T(same?"Setup.SameAgain":"Setup.RulesStay"));
        TimingChoice();
        var link=new Hyperlink(new Run(Text.T("Setup.ViewNotices")));
        link.Click+=delegate{ShowNotices();};
        body.Children.Add(new TextBlock(link){Margin=new Thickness(0,4,0,4)});
        AddButton(Text.T("Setup.Cancel"),false,Close).IsCancel=true;
        AddButton(Text.T(fresh?"Setup.Install":same?"Setup.Reinstall":"Setup.Update"),true,delegate{Work(false);});
    }

    void AskUninstall(){
        Clear();
        if(installed==null && !Directory.Exists(Product.Dir)){
            Heading(Text.T("Setup.NotInstalled"),null);
            Note(Text.T("Setup.NothingToRemove"));
            ExitCode=0;
            AddButton(Text.T("Setup.Close"),true,Close);
            return;
        }
        Heading(Text.T("Setup.WillUninstall","version",installed??Product.Version),null);
        TimingChoice();
        rules=new CheckBox{Margin=new Thickness(0,4,0,4),Content=Wrapped(Text.T("Setup.DeleteRules"))};
        body.Children.Add(rules);
        // where they are: those of the user signed in to this session, as Engine.Uninstall finds them (not shown when that
        // cannot be found out)
        string where=null;
        try{string sid=Product.SessionSid();where=sid==null?Product.RulesDir:Product.RulesDirOf(sid);hadRules=File.Exists(Path.Combine(where,"rules.ini"));}
        catch(Exception e){Log.Line("rules folder not shown: "+e.Message);}
        if(where!=null){rules.Margin=new Thickness(0,4,0,0);body.Children.Add(new TextBlock{Text=where,TextWrapping=TextWrapping.Wrap,Foreground=Muted,Margin=new Thickness(20,0,0,4)});}
        AddButton(Text.T("Setup.Cancel"),false,Close).IsCancel=true;
        AddButton(Text.T("Setup.Uninstall"),true,delegate{Work(true);});
    }

    void Work(bool remove){
        engine.RestartExplorer=now!=null && now.IsChecked==true;
        engine.RemoveRules=rules!=null && rules.IsChecked==true;
        Clear();
        Para(Text.T(remove?"Setup.Removing":"Setup.Installing"));
        working=true;
        ThreadPool.QueueUserWorkItem(delegate{
            Exception error=null;
            try{if(remove)engine.Uninstall();else engine.Install();}
            catch(Exception e){error=e;Log.Line("error: "+e);}
            Dispatcher.BeginInvoke(new Action(delegate{
                working=false;
                if(error!=null)ShowFailed(remove,error);else ShowDone(remove);
            }));
        });
    }

    void ShowDone(bool remove){
        Clear();
        ExitCode=engine.Deferred?3010:0;
        if(remove){
            Heading(Text.T("Setup.Uninstalled"),Good);
            // with no rules to begin with, nothing is said of keeping them, and deleting them finds none
            string rulesLine=engine.RulesLeft?Text.T("Setup.RulesLinked"):
                 !engine.RemoveRules?(hadRules==false?null:Text.T("Setup.RulesKept")):
                 Text.T(hadRules==false?"Setup.NoRulesToDelete":"Setup.RulesDeleted");
            if(rulesLine!=null)Para(rulesLine);
            if(engine.Deferred)Para(Text.T("Setup.UninstallDeferred"));
            AddButton(Text.T("Setup.Close"),true,Close);
            return;
        }
        Heading(Text.T(installed==null?"Setup.Installed":"Setup.Updated"),Good);
        if(engine.Deferred)Para(Text.T("Setup.InstallDeferred"));
        else Para(Text.T("Setup.NewWindows"));
        Note(Text.T("Setup.ShiftHint"));
        if(!File.Exists(Path.Combine(Product.RulesDir,"rules.ini")))Note(Text.T("Setup.NoRuleYet"));
        AddButton(Text.T("Setup.Close"),false,Close);
        AddButton(Text.T("Setup.OpenSettings"),true,OpenSettings);
    }

    void ShowFailed(bool remove,Exception error){
        Clear();
        ExitCode=1;
        Heading(Text.T(remove?"Setup.UninstallFailed":"Setup.InstallFailed"),Bad);
        // what to do in the setup's language; the error's own words (FileTint's are English) below it, muted
        Para(Text.T("Setup.TryAgain"));
        Note(error.Message);
        Note(Text.T("Setup.Log","path",Log.Path));
        AddButton(Text.T("Setup.Close"),true,Close);
    }

    void ShowUnsupported(string why){
        Clear();
        ExitCode=2;
        Heading(Text.T("Setup.CannotInstall"),Bad);
        Para(why);
        Note(Text.T("Setup.NothingChanged"));
        AddButton(Text.T("Setup.Close"),true,Close);
    }

    // through the running shell, so the settings app does not inherit administrator rights from this window
    void OpenSettings(){
        try{Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"\""+Product.SettingsPath+"\"");}
        catch(Exception e){Log.Line("could not open the settings: "+e.Message);}
        Close();
    }

    void ShowNotices(){
        string text=Encoding.UTF8.GetString(Product.Resource("LICENSE.txt"))+"\r\n\r\n"+Encoding.UTF8.GetString(Product.Resource("THIRD-PARTY-NOTICES.md"));
        var box=new TextBox{Text=text.Replace("\r\n","\n").Replace("\n","\r\n"),IsReadOnly=true,FontFamily=new FontFamily("Consolas"),FontSize=12,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(8)};
        new Window{Title=Text.T("Setup.NoticesTitle"),Width=680,Height=560,Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=box}.ShowDialog();
    }
}
