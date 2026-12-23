using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace FileTintSettings {

// The small window File Explorer's menu opens ("New rule from this name…") for an item nothing paints: a rule from its
// name (without the extension), its folder and a colour; the settings app has the other conditions. From a folder's
// empty space ("New rule for this folder…") it is a rule for that folder, its name still to be typed. While it is open
// its rule is in preview.ini, which File Explorer paints with after the other rules of its folder, so the rule shows on
// the files themselves as it is edited. "Add rule" adds it to rules.ini; Cancel, or closing the window, deletes the
// preview.
internal sealed class NewRuleWindow : Window {
    public const string MutexName=@"Local\FileTintNewRule";
    readonly string folder;
    readonly ComboBox match=new ComboBox{HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top};
    readonly ChipField names=new ChipField{Margin=new Thickness(8,0,0,0)};
    readonly TextBlock hint=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=12,Margin=new Thickness(0,4,0,0)};
    readonly RadioButton here=new RadioButton{GroupName="Where",Content=T.OneFolder,MinWidth=0},
                         everywhere=new RadioButton{GroupName="Where",Content=T.AllFolders,MinWidth=0,Margin=new Thickness(0,8,0,0)};
    readonly CheckBox subfolders=new CheckBox{Content=T.Subfolders,IsChecked=true,Margin=new Thickness(32,4,0,0)};
    readonly List<RadioButton> swatches=new List<RadioButton>();
    readonly TextBox hex=new TextBox{Width=112,MaxLength=7};
    readonly Border hexSwatch=new Border{Width=32,Height=32,CornerRadius=new CornerRadius(4),BorderThickness=new Thickness(1),BorderBrush=new SolidColorBrush(Color.FromArgb(0x8C,0x80,0x80,0x80)),Margin=new Thickness(8,0,0,0)};
    readonly DockPanel hexLine=new DockPanel{Margin=new Thickness(0,12,0,0),Visibility=Visibility.Collapsed};
    readonly TextBlock full=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=12,Margin=new Thickness(0,16,0,0),Visibility=Visibility.Collapsed};
    readonly Button add=new Button{Content=T.Add,MinWidth=96,Height=32,IsDefault=true}, cancel=new Button{Content=T.Cancel,MinWidth=96,Height=32,Margin=new Thickness(8,0,0,0),IsCancel=true};
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(150)};
    string color;
    bool picking, added, isFull;
    int rulesThere; // the rules in rules.ini when it was last read here

    // a colour to choose: its colour, a ring when chosen
    static readonly ControlTemplate swatchLook=(ControlTemplate)XamlReader.Parse(
        "<ControlTemplate TargetType='RadioButton' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>"+
        "<Grid Background='Transparent'><Border Name='Ring' Margin='-4' CornerRadius='6' BorderThickness='2' BorderBrush='Transparent'/>"+
        "<Border CornerRadius='4' BorderThickness='1' BorderBrush='#2E000000' Background='{TemplateBinding Background}'/></Grid>"+
        "<ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'><Setter TargetName='Ring' Property='BorderBrush' Value='{DynamicResource AccentFillColorDefaultBrush}'/></Trigger></ControlTemplate.Triggers>"+
        "</ControlTemplate>");

    // inFolder ("/newrulein <folder>"): a rule for that folder, with no name typed yet
    public NewRuleWindow(string path,bool inFolder){
        string name=Path.GetFileName(path),parent=Path.GetDirectoryName(path);
        // a file's name without its extension (after the last dot, not a leading one), as File Explorer's helper takes it;
        // a folder's whole name
        int dot=name.LastIndexOf('.');
        string typed=inFolder?"":!Directory.Exists(path) && dot>0 && dot+1<name.Length?name.Substring(0,dot):name;
        folder=inFolder?RulesFile.FolderKey(path):parent!=null && RulesFile.ValidFolder(parent)?RulesFile.FolderKey(parent):"";
        Title=T.NewRuleTitle;Width=440;SizeToContent=SizeToContent.Height;ResizeMode=ResizeMode.NoResize;FontSize=14;
        if(T.Font!=null)FontFamily=new FontFamily(T.Font);
        WindowStartupLocation=WindowStartupLocation.Manual;

        var body=new StackPanel();
        var intro=new TextBlock{Text=inFolder?T.NewRuleInIntro(folder):T.NewRuleIntro(name),TextWrapping=TextWrapping.Wrap,FontSize=12};
        intro.SetResourceReference(TextBlock.ForegroundProperty,"TextFillColorSecondaryBrush");
        body.Children.Add(intro);
        body.Children.Add(Heading(T.Name));
        foreach(string m in T.Matches)match.Items.Add(new ComboBoxItem{Content=m});
        match.SelectedIndex=0;match.MinWidth=T.Fit(144,132,144);
        AutomationProperties.SetName(match,T.MatchBoxName);
        names.Label(T.Name);names.Placeholder=T.NamePlaceholder;
        var nameLine=new DockPanel();DockPanel.SetDock(match,Dock.Left);nameLine.Children.Add(match);nameLine.Children.Add(names);
        body.Children.Add(nameLine);body.Children.Add(hint);
        body.Children.Add(Heading(T.Where));
        body.Children.Add(here);
        var place=new TextBlock{Text=folder,FontSize=12,Margin=new Thickness(32,4,0,0),TextTrimming=TextTrimming.CharacterEllipsis};
        place.SetResourceReference(TextBlock.ForegroundProperty,"TextFillColorSecondaryBrush");
        body.Children.Add(place);
        body.Children.Add(subfolders);body.Children.Add(everywhere);
        body.Children.Add(Heading(T.ColorTitle));
        // rules.ini as the window opens (unreadable: no last colour, and room for a rule until "Add rule" reads it again)
        RulesFile.Snapshot now=null;
        try{now=RulesFile.Locked(()=>RulesFile.ReadAll(T.NewRule));}catch(IOException){}catch(UnauthorizedAccessException){}
        // the six colours, and first the colour last painted with when it is none of them; that one is chosen
        string last=now?.Last??"";
        var colors=T.Colors.Select((c,i)=>new[]{c,T.ColorNames[i]}).ToList();
        if(last.Length>0 && !T.Colors.Contains(last))colors.Insert(0,new[]{last,last});
        color=last.Length>0?last:T.Colors[0];
        var row=new WrapPanel();
        foreach(var c in colors){
            var s=new RadioButton{GroupName="Color",Width=28,Height=28,MinWidth=0,MinHeight=0,Padding=new Thickness(0),Margin=new Thickness(4,4,8,4),Template=swatchLook,Background=MainWindow.BrushOf(c[0]),Tag=c[0],IsChecked=c[0]==color};
            AutomationProperties.SetName(s,c[1]);
            s.Checked+=delegate{if(picking)return;color=(string)s.Tag;hex.Text=color;Changed();};
            swatches.Add(s);row.Children.Add(s);
        }
        var other=new Button{Content=T.OtherColor,Height=32,Padding=new Thickness(12,0,12,0),Margin=new Thickness(0,4,0,4),VerticalAlignment=VerticalAlignment.Center};
        other.Click+=delegate{hexLine.Visibility=Visibility.Visible;hex.Focus();hex.SelectAll();};
        row.Children.Add(other);
        body.Children.Add(row);
        AutomationProperties.SetName(hex,T.HexName);
        hex.Text=color;hexSwatch.Background=MainWindow.BrushOf(color);
        DockPanel.SetDock(hex,Dock.Left);hexLine.Children.Add(hex);hexLine.Children.Add(hexSwatch);
        body.Children.Add(hexLine);
        full.SetResourceReference(TextBlock.ForegroundProperty,"SystemFillColorCriticalBrush");
        body.Children.Add(full);

        var bodyBox=new Border{Padding=new Thickness(24,16,24,24),BorderThickness=new Thickness(0,1,0,1),Child=body};
        bodyBox.SetResourceReference(Border.BackgroundProperty,"LayerFillColorDefaultBrush");
        bodyBox.SetResourceReference(Border.BorderBrushProperty,"CardStrokeColorDefaultBrush");
        add.SetResourceReference(StyleProperty,"AccentButtonStyle");
        var foot=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(24,20,24,20)};
        foot.Children.Add(add);foot.Children.Add(cancel);
        var all=new DockPanel();DockPanel.SetDock(foot,Dock.Bottom);all.Children.Add(foot);all.Children.Add(bodyBox);
        Content=all;

        if(folder.Length>0)here.IsChecked=true;else{here.IsEnabled=subfolders.IsEnabled=false;everywhere.IsChecked=true;}
        rulesThere=now?.Rules.Count??0;
        CheckFull();
        names.Typed=typed;
        names.Changed+=delegate{Changed();};
        match.SelectionChanged+=delegate{Changed();};
        foreach(var box in new System.Windows.Controls.Primitives.ToggleButton[]{here,subfolders}){box.Checked+=delegate{Changed();};box.Unchecked+=delegate{Changed();};}
        hex.TextChanged+=delegate{
            hexSwatch.Background=MainWindow.BrushOf(hex.Text);
            // a code being typed that is not a colour yet: no colour, so no rule to add or show
            if(!RulesFile.ValidColor(hex.Text)){
                color="";
                picking=true;foreach(var s in swatches)s.IsChecked=false;picking=false;
                Changed();return;
            }
            color=hex.Text.ToUpperInvariant();
            // the colour typed chooses its swatch, or none
            picking=true;foreach(var s in swatches)s.IsChecked=string.Equals((string)s.Tag,color,StringComparison.OrdinalIgnoreCase);picking=false;
            Changed();
        };
        timer.Tick+=delegate{Preview();};
        add.Click+=delegate{AddRule();};
        // IsCancel closes only a modal window: this one is not
        cancel.Click+=delegate{Close();};
        Closed+=delegate{timer.Stop();if(!added)Try(RulesFile.DeletePreview);};
        Activated+=delegate{
            try{rulesThere=RulesFile.Locked(()=>RulesFile.ReadAll(T.NewRule)).Rules.Count;}catch(IOException){}catch(UnauthorizedAccessException){}
            CheckFull();add.IsEnabled=!isFull && Current()!=null;
        };
        SourceInitialized+=delegate{BesideCursor(false);Program.Mark(this,Program.NewRuleMark);Program.FollowGrey(this);};
        Loaded+=delegate{BesideCursor(true);names.FocusTyping();};
        Changed();
    }
    static TextBlock Heading(string text){return new TextBlock{Text=text,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,16,0,8)};}
    // At the limit: no rule to add, and why. Checked again, with rules.ini read again, each time the window is activated:
    // the limit may have been raised in the settings app meanwhile, as the message says, or a rule deleted there ("Add
    // rule" reads rules.ini again under the lock).
    void CheckFull(){
        int max=RulesFile.MaxRules;
        isFull=rulesThere>=max;
        full.Text=T.RulesFull(max);
        full.Visibility=isFull?Visibility.Visible:Visibility.Collapsed;
    }

    // the rule the window shows, or null while it is not one (no name, a name that cannot be one, no valid colour)
    Rule Current(){
        string word=string.Join("|",names.Names());
        if(word.Length==0 || word.Length>255 || word.StartsWith("'") && word.EndsWith("'") || !RulesFile.ValidColor(color))return null;
        var r=new Rule{Word=word,Match=match.SelectedIndex,Color=color,Text=RulesFile.Light(color)?"#000000":""};
        if(here.IsChecked==true){r.Folder=folder;r.Subfolders=subfolders.IsChecked==true;}
        return r;
    }
    string RuleName(){string n=string.Join(", ",names.Names());return n.Length>64?n.Substring(0,64):n;}
    void Changed(){
        bool bad=names.BadTyping;
        names.Bad=bad;
        hint.Text=bad?T.NameChars:T.NewRuleHint;
        if(bad)hint.SetResourceReference(TextBlock.ForegroundProperty,"SystemFillColorCriticalBrush");else hint.SetResourceReference(TextBlock.ForegroundProperty,"TextFillColorSecondaryBrush");
        subfolders.IsEnabled=here.IsChecked==true;
        add.IsEnabled=!isFull && Current()!=null;
        timer.Stop();timer.Start();
    }
    // File Explorer paints with the rule as it is now; without one, with none
    void Preview(){
        timer.Stop();
        var r=Current();
        Try(()=>{if(r!=null)RulesFile.SavePreview(RuleName(),r);else RulesFile.DeletePreview();});
    }
    // the preview is only a look: a file that cannot be written now leaves File Explorer as it was
    static void Try(Action act){try{act();}catch(IOException){}catch(UnauthorizedAccessException){}}
    void AddRule(){
        var r=Current();
        if(r==null || isFull)return;
        timer.Stop();
        try{
            // read, added to and written under the lock, so a change made elsewhere just before is kept
            bool room=RulesFile.Locked(()=>{
                var now=RulesFile.ReadAll(T.NewRule);
                rulesThere=now.Rules.Count;
                if(rulesThere>=RulesFile.MaxRules)return false;
                now.Rules.Add(new RulesFile.Entry{Name=RuleName(),Enabled=true,Rule=r});
                RulesFile.Write(now.Rules,now.Items,now.Last,now.PastRules,now.PastItems,now.ExcludeLines);
                return true;
            });
            if(!room){CheckFull();Changed();return;}
            RulesFile.Announce(true);
        }catch(Exception e){MessageWindow.Tell(this,T.SaveFailed,e.Message);return;}
        added=true;
        Try(RulesFile.DeletePreview);
        Close();
    }

    // Beside where the menu was opened, so the files the rule paints stay in sight: right of the pointer, or left of it
    // when there is no room, within the screen's work area (checked again once the window has its height).
    [StructLayout(LayoutKind.Sequential)] struct Point32 {public int X,Y;}
    [StructLayout(LayoutKind.Sequential)] struct Rect32 {public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)] struct MonitorInfo {public int Size;public Rect32 Monitor,Work;public int Flags;}
    [DllImport("user32")] static extern bool GetCursorPos(out Point32 p);
    [DllImport("user32")] static extern IntPtr MonitorFromPoint(Point32 p,uint flags);
    [DllImport("user32")] static extern bool GetMonitorInfo(IntPtr monitor,ref MonitorInfo info);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr hwnd,out Rect32 r);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int cx,int cy,uint flags);
    Point32 pointer;
    void BesideCursor(bool fit){
        var hwnd=new WindowInteropHelper(this).Handle;
        if(!fit)GetCursorPos(out pointer);
        var info=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
        if(!GetMonitorInfo(MonitorFromPoint(pointer,2),ref info) || !GetWindowRect(hwnd,out Rect32 r))return;
        int w=r.Right-r.Left,h=r.Bottom-r.Top,gap=24;
        int x=pointer.X+gap+w<=info.Work.Right?pointer.X+gap:pointer.X-gap-w;
        int y=pointer.Y-40;
        x=Math.Max(info.Work.Left,Math.Min(x,info.Work.Right-w));y=Math.Max(info.Work.Top,Math.Min(y,info.Work.Bottom-h));
        if(fit && x==r.Left && y==r.Top)return;
        SetWindowPos(hwnd,IntPtr.Zero,x,y,0,0,0x0001|0x0004|0x0010); // no size, no z-order, no activation
    }

    // "/newrule <path>", "/newrulein <folder>": one window at a time; another request brings that one forward
    public static void Run(string path,bool inFolder){
        using(new Mutex(true,MutexName,out bool owns)){
            if(!owns){Program.Raise(Program.NewRuleMark);return;}
            // File Explorer gives a drive's root as "D:"
            if(inFolder && path.Length==2 && path[1]==':')path+="\\";
            if(!RulesFile.ValidFolder(path) || !inFolder && path.EndsWith("\\"))return;
            var app=new Application{ThemeMode=ThemeMode.System};
            app.Run(new NewRuleWindow(path,inFolder));
        }
    }
}
}
