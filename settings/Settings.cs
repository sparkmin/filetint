using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Ellipse = System.Windows.Shapes.Ellipse;

namespace FileTintSettings {

// What the editor shows for a rule, as typed: kept per rule while it is being edited, so a value that is not valid yet
// is still there after looking at another rule. Only valid values reach the rule's Saved state and the file.
internal sealed class Draft {
    public bool InFolder, UseKind, UseName, WithExt, MatchCase, UseExt, UseDate, UseSize, ThemeText, UseDark, DarkThemeText, ByDay, UseGradient, GradientDown;
    // the folder lines as typed, and those of the folders the rule skips (never changed in place: a copy of the draft
    // shares them)
    public Site[] Folders, Excluded;
    // Keyword, Exts: the chips joined by '|'; KeywordTyped, ExtTyped: what is typed after them; KeywordKept, ExtKept: what
    // counts in place of typing that cannot be a name (ChipField.Kept)
    public string Keyword, KeywordTyped, KeywordKept, Exts, ExtTyped, ExtKept, Days, Days2, SizeValue, SizeValue2, Hex, TextHex;
    // ByDay: the date condition as days of the month (Day1, Day2) rather than a number of days; DateMode is the same list
    // for both (0 within or from, 1 before or until, 2 between)
    public string Day1, Day2, DarkHex, DarkTextHex, EndHex, DarkEndHex;
    public int Kind, Match, DateMode, SizeUnit, SizeMode;
    public Draft Copy(){return (Draft)MemberwiseClone();}
}

// One rule in the list.
internal sealed class RuleItem : INotifyPropertyChanged {
    string name, warn; bool enabled, problem, fresh; Rule saved;
    public Draft Draft;
    public RuleItem(string name,bool enabled,Rule saved){this.name=name;this.enabled=enabled;this.saved=saved;}
    public event PropertyChangedEventHandler PropertyChanged;
    // its lines under its second and later folders tell the same changes
    void Changed(params string[] names){
        foreach(string n in names){PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(n));foreach(var c in copies.Values)c.Changed(n);}
    }
    public string Name{get{return name;}set{name=value;Changed(nameof(Name),nameof(DisplayName));}}
    public bool Enabled{get{return enabled;}set{if(enabled==value)return;enabled=value;Changed(nameof(Enabled));}}
    // the conditions and colours in the file: the last valid ones
    public Rule Saved{get{return saved;}set{
        saved=value;
        // a line under a folder the rule no longer has (or now has first) goes
        foreach(string f in copies.Keys.ToList())
            if(string.Equals(f,value.Folder,StringComparison.OrdinalIgnoreCase) || !value.More.Any(s=>string.Equals(s.Folder,f,StringComparison.OrdinalIgnoreCase)))copies.Remove(f);
        Changed(nameof(Summary),nameof(More),nameof(Also),nameof(FullSummary),nameof(ChipBack),nameof(ChipFore),nameof(HasText),nameof(HasDark),nameof(ChipLightFore),nameof(ChipDarkBack),nameof(ChipDarkFore));
    }}
    // A rule for several folders shows in the list under each: this item under its first folder (and under "All folders"
    // when it has none), a RuleCopy under each of the others, made as the list needs it.
    readonly Dictionary<string,RuleCopy> copies=new Dictionary<string,RuleCopy>(StringComparer.OrdinalIgnoreCase);
    public RuleCopy CopyAt(string folder){if(!copies.TryGetValue(folder,out var c))copies[folder]=c=new RuleCopy(this,folder);return c;}
    public bool Owns(RuleCopy c){return copies.TryGetValue(c.Folder,out var x) && x==c;}
    // the editor holds values that are not valid (or the rule never had valid ones): File Explorer does not show them
    public bool Problem{get{return problem;}set{if(problem==value)return;problem=value;Changed(nameof(Problem));}}
    // with Problem: the rule never had valid conditions and nothing typed is wrong (a new rule), so the list says what it
    // waits for, not an error
    public bool Fresh{get{return fresh;}set{if(fresh==value)return;fresh=value;Changed(nameof(Fresh),nameof(WarnText));}}
    public string DisplayName{get{return name.Trim().Length>0?name:T.Untitled;}}
    public string Summary{get{return T.Summary(saved,true);}}
    // the rule's other folders beside its name ("C:\세무에도 적용"; "" with none), in the parts that Text.Also gives; the
    // summary and this together are the line's tooltip
    public string[] Also{get{return T.Also(saved,saved.Folder);}}
    public string More{get{return string.Concat(Also);}}
    public string FullSummary{get{return T.WithSkipped(T.WithMore(Summary,More),saved.Excluded);}}
    public string ChipText{get{return T.Chip;}}
    // what the list says with Problem: set by the editor (MainWindow.Validate), else after Fresh
    public string WarnText{get{return warn??(fresh?T.Waiting:T.Fix);}set{if(warn==value)return;warn=value;Changed(nameof(WarnText));}}
    public string SwitchName{get{return T.SwitchName;}}
    public Brush ChipBack{get{return MainWindow.FillOf(saved.Color,saved.Gradient>0?saved.End:"",saved.Gradient==2);}}
    public bool HasText{get{return saved.Text.Length>0;}}
    public Brush ChipFore{get{return HasText?MainWindow.BrushOf(saved.Text):null;}}
    // with a dark theme's colours the chip is two halves, each with its theme's text colour
    public bool HasDark{get{return saved.Dark.Length>0;}}
    public Brush ChipLightFore{get{return MainWindow.ChipText(saved.Text,false);}}
    public Brush ChipDarkBack{get{return MainWindow.FillOf(saved.Dark,saved.Gradient>0?saved.DarkEnd:"",saved.Gradient==2);}}
    public Brush ChipDarkFore{get{return MainWindow.ChipText(saved.DarkText,true);}}
    public override string ToString(){return DisplayName;}
    // how many folder lines the rule sits inside in the list: one step in for each
    int depth;
    public int Depth{get{return depth;}set{if(depth==value)return;depth=value;Changed(nameof(Indent));}}
    public Thickness Indent{get{return new Thickness(depth*TreePanel.Step,2,0,2);}} // rules are cards, 4 apart
}

// A rule's line under one of its second and later folders: it looks as the rule's own line does (the same template, the
// same name for UI Automation), says whether the folders inside this folder count, and stands for the rule.
internal sealed class RuleCopy : INotifyPropertyChanged {
    public RuleCopy(RuleItem rule,string folder){Rule=rule;Folder=folder;}
    public RuleItem Rule{get;}
    public string Folder{get;}
    public event PropertyChangedEventHandler PropertyChanged;
    internal void Changed(string name){PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(name));}
    public bool Enabled{get{return Rule.Enabled;}set{Rule.Enabled=value;}}
    public bool Problem{get{return Rule.Problem;}}
    public bool Fresh{get{return Rule.Fresh;}}
    public string DisplayName{get{return Rule.DisplayName;}}
    public string Summary{get{
        var s=Rule.Saved.More.FirstOrDefault(m=>string.Equals(m.Folder,Folder,StringComparison.OrdinalIgnoreCase));
        return T.Summary(Rule.Saved,true,s.Folder==null || s.Subfolders);
    }}
    public string[] Also{get{return T.Also(Rule.Saved,Folder);}}
    public string More{get{return string.Concat(Also);}}
    public string FullSummary{get{return T.WithSkipped(T.WithMore(Summary,More),Rule.Saved.Excluded);}}
    public string ChipText{get{return Rule.ChipText;}}
    public string WarnText{get{return Rule.WarnText;}}
    public string SwitchName{get{return Rule.SwitchName;}}
    public Brush ChipBack{get{return Rule.ChipBack;}}
    public bool HasText{get{return Rule.HasText;}}
    public Brush ChipFore{get{return Rule.ChipFore;}}
    public bool HasDark{get{return Rule.HasDark;}}
    public Brush ChipLightFore{get{return Rule.ChipLightFore;}}
    public Brush ChipDarkBack{get{return Rule.ChipDarkBack;}}
    public Brush ChipDarkFore{get{return Rule.ChipDarkFore;}}
    public override string ToString(){return DisplayName;}
    int depth;
    public int Depth{get{return depth;}set{if(depth==value)return;depth=value;Changed(nameof(Indent));}}
    public Thickness Indent{get{return new Thickness(depth*TreePanel.Step,2,0,2);}}
}

// The last line under "All folders" (the list's last line when it has no folder lines), while there are rules for every
// folder: how many folders those rules do not paint in. Not a rule; chosen, the editor shows those folders.
internal sealed class ExcludeRow : INotifyPropertyChanged {
    int count;
    public int Count{get{return count;}set{if(count==value)return;count=value;PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(Label)));}}
    public string Label{get{return T.ExcludedCount(count);}}
    public event PropertyChangedEventHandler PropertyChanged;
    public override string ToString(){return Label;}
    public Thickness Indent{get{return new Thickness(0,2,0,2);}}
}

// An item painted directly (or set not to be painted) in the list: under its folder's line, before that folder's rules.
internal sealed class ItemEntry : INotifyPropertyChanged {
    public ItemEntry(Item item){Item=item;}
    public Item Item{get;}
    public event PropertyChangedEventHandler PropertyChanged;
    void Changed(params string[] names){foreach(string n in names)PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(n));}
    public void Refresh(){Changed(nameof(DisplayName),nameof(Note),nameof(Skip),nameof(Missing),nameof(Glyph),nameof(ChipBack),nameof(ChipFore),nameof(HasText),
                                  nameof(HasDark),nameof(ChipLightFore),nameof(ChipDarkBack),nameof(ChipDarkFore));}
    // what the look-up found (MainWindow.LookUp): whether it is there and a folder, its date and size (for the rules'
    // notes), and its drive's file system when that is why it is not followed ("" otherwise, null on a network location)
    public bool Known{get;set;}
    public bool Missing{get;set;}
    public bool IsFolder{get;set;}
    public DateTime Modified{get;set;}
    public long Size{get;set;}
    public string DriveSystem{get;set;}="";
    // the rule that paints it when it is not chosen directly (null: none), told on its line and in its editor
    string rule;
    public string Rule{get{return rule;}set{if(rule==value)return;rule=value;Changed(nameof(Note));}}
    public string DisplayName{get{return System.IO.Path.GetFileName(Item.Where);}}
    // the folder it is in, as a rule's folder is written ("D:\" for a drive's root); a share's root stands for itself
    public string Folder{get{string parent=System.IO.Path.GetDirectoryName(Item.Where);return parent==null?Item.Where:RulesFile.FolderKey(parent);}}
    public bool Skip{get{return Item.Skip;}}
    public string Note{get{return Item.Skip?T.LeftOut(rule):T.PaintedDirectly;}}
    public string MissingText{get{return T.Missing;}}
    public string Glyph{get{return Item.Skip?"\uE733":IsFolder?"\uE8B7":"\uE8A5";}}
    public Brush ChipBack{get{return Item.Skip?Brushes.Transparent:MainWindow.FillOf(Item.Color,Item.Gradient>0?Item.End:"",Item.Gradient==2);}}
    public bool HasText{get{return !Item.Skip && Item.Text.Length>0;}}
    public Brush ChipFore{get{return HasText?MainWindow.BrushOf(Item.Text):null;}}
    public bool HasDark{get{return !Item.Skip && Item.Dark.Length>0;}}
    public Brush ChipLightFore{get{return MainWindow.ChipText(Item.Text,false);}}
    public Brush ChipDarkBack{get{return MainWindow.FillOf(Item.Dark,Item.Gradient>0?Item.DarkEnd:"",Item.Gradient==2);}}
    public Brush ChipDarkFore{get{return MainWindow.ChipText(Item.DarkText,true);}}
    public override string ToString(){return DisplayName;}
    int depth;
    public int Depth{get{return depth;}set{if(depth==value)return;depth=value;Changed(nameof(Indent));}}
    public Thickness Indent{get{return new Thickness(depth*TreePanel.Step,2,0,2);}}
}

// A folder line in the list, above the rules for that folder (or "All folders", above the rules for every folder). It
// is not a rule and cannot be selected: a click, Enter or Space folds or unfolds it.
internal sealed class FolderRow : INotifyPropertyChanged {
    public FolderRow(string key,string label,int depth,double top){Key=key;Label=label;Depth=depth;Indent=new Thickness(depth*TreePanel.Step,top,0,0);}
    public string Key{get;}
    public string Label{get;}
    public int Depth{get;}
    public Thickness Indent{get;}
    public bool IsFolder{get{return Key.Length>0;}}
    public bool Same(FolderRow other){return other.Key==Key && other.Label==Label && other.Depth==Depth && other.Indent==Indent;}
    public override string ToString(){return Label;}
    public event PropertyChangedEventHandler PropertyChanged;
    // folded: its items, rules and the folders inside it are hidden. Inside: every item and rule under the line, in the
    // folders inside too
    public bool Folded{get;private set;}
    public List<object> Inside{get;private set;}=new List<object>();
    public string CountText{get{return T.TreeCount(Inside.Select(o=>o is RuleCopy c?c.Rule:o).OfType<RuleItem>().Distinct().Count(),Inside.OfType<ItemEntry>().Count());}} // a rule once, under however many of its folders
    public string Status{get{return Folded?T.Folded+", "+CountText:"";}}
    public void Fold(bool folded,List<object> inside){
        Folded=folded;Inside=inside;
        foreach(string n in new[]{nameof(Folded),nameof(CountText),nameof(Status)})PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(n));
    }
    // folded with the rule or item being edited inside: the line shows the selection instead
    public bool Holds{get;private set;}
    public void Hold(object current){
        bool holds=Folded && current!=null && Inside.Contains(current);
        if(holds==Holds)return;
        Holds=holds;PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(Holds)));
    }
}

// Rules, folder lines and the excluded folders' line take different row styles.
internal sealed class RowStyle : StyleSelector {
    readonly Style rule,folder,exclude;
    public RowStyle(Style rule,Style folder,Style exclude){this.rule=rule;this.folder=folder;this.exclude=exclude;}
    public override Style SelectStyle(object item,DependencyObject container){return item is FolderRow?folder:item is ExcludeRow?exclude:rule;}
}

// Children side by side, cut short when they do not fit (a rule's line in the list, Window.xaml): the name and its other
// folders share the room, the shorter keeping its width while under half of it, else half each; with Middle, of the
// three parts of those folders only the folder (the middle) is cut, the words around it stay.
internal sealed class SideBySide : Panel {
    public bool Middle{get;set;}
    protected override Size MeasureOverride(Size room){
        var k=InternalChildren.Cast<UIElement>().ToArray();
        foreach(var c in k)c.Measure(new Size(double.PositiveInfinity,room.Height));
        double[] w=k.Select(c=>c.DesiredSize.Width).ToArray();
        if(w.Sum()>room.Width){
            if(Middle){w[0]=Math.Min(w[0],room.Width);w[2]=Math.Min(w[2],room.Width-w[0]);w[1]=room.Width-w[0]-w[2];}
            else{double half=room.Width/2;if(w[1]<=half)w[0]=room.Width-w[1];else if(w[0]<=half)w[1]=room.Width-w[0];else w[0]=w[1]=half;}
            for(int i=0;i<k.Length;i++)k[i].Measure(new Size(w[i],room.Height));
        }
        return new Size(k.Sum(c=>c.DesiredSize.Width),k.Max(c=>c.DesiredSize.Height));
    }
    protected override Size ArrangeOverride(Size size){
        double x=0;
        foreach(UIElement c in InternalChildren){c.Arrange(new Rect(x,0,c.DesiredSize.Width,size.Height));x+=c.DesiredSize.Width;}
        return size;
    }
}

// The list's panel. A hairline runs down the left of each folder's rules and the folder lines inside it, under the
// folder's chevron: drawn in the room the indent leaves, so it runs on through the gaps between rows.
internal sealed class TreePanel : VirtualizingStackPanel {
    public const double Step=19, Line=11;
    public static readonly DependencyProperty LineBrushProperty=DependencyProperty.Register(nameof(LineBrush),typeof(Brush),typeof(TreePanel),
        new FrameworkPropertyMetadata(null,(d,e)=>((TreePanel)d).DrawLines()));
    public Brush LineBrush{get{return (Brush)GetValue(LineBrushProperty);}set{SetValue(LineBrushProperty,value);}}
    readonly DrawingGroup lines=new DrawingGroup();
    public TreePanel(){SetResourceReference(LineBrushProperty,"DividerStrokeColorDefaultBrush");}
    protected override Size ArrangeOverride(Size size){Size done=base.ArrangeOverride(size);DrawLines();return done;}
    protected override void OnRender(DrawingContext dc){base.OnRender(dc);dc.DrawDrawing(lines);}
    // a wheel notch: 50 px for each of Windows' wheel lines (150 by default), about the three lines it moved by lines
    public override void MouseWheelDown(){SetVerticalOffset(VerticalOffset+WheelStep);}
    public override void MouseWheelUp(){SetVerticalOffset(Math.Max(0,VerticalOffset-WheelStep));}
    static double WheelStep{get{return 50*Math.Max(1,SystemParameters.WheelScrollLines);}}
    void DrawLines(){
        using(var dc=lines.Open()){
            if(LineBrush==null)return;
            foreach(UIElement child in InternalChildren){
                var row=child as FrameworkElement;if(row==null)continue;
                int depth=row.DataContext is RuleItem r?r.Depth:row.DataContext is RuleCopy c?c.Depth:row.DataContext is ItemEntry i?i.Depth:row.DataContext is FolderRow f?f.Depth:0;
                Rect slot=LayoutInformation.GetLayoutSlot(row);
                for(int k=0;k<depth;k++){
                    double x=Line+k*Step;
                    dc.PushGuidelineSet(new GuidelineSet(new[]{x,x+1},new double[0]));
                    dc.DrawRectangle(LineBrush,null,new Rect(x,slot.Top,1,slot.Height));
                    dc.Pop();
                }
            }
        }
    }
}

// Folder lines, for a rule's folders and for the excluded folders: each a path box (typed or pasted), a "Subfolders"
// check and a remove button, with what is wrong with the path, or that the folder cannot be found now, under it; then
// "Add folder", which opens Windows' folder picker. A rule's lines are never none: with no folder there is one, empty,
// and its remove button empties it. Automation ids carry the line's number ("FolderPath2", "ExcludePath1"); a rule's
// first line keeps the ids from before a rule had several folders (FolderPath, Subfolders).
internal sealed class FolderList {
    sealed class Line {public StackPanel Box;public TextBox Path;public TextBlock Sample,Status,GoneText;public CheckBox Sub;public Button Remove;public DockPanel Gone;public string Looked="";public int Ticket;}
    readonly Window owner; readonly StackPanel host; readonly bool rule, own; readonly int max;
    readonly Button add=new Button{Height=32,Padding=new Thickness(12,0,12,0),HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,4,0,0)};
    readonly TextBlock fullNote=new TextBlock{FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,0),Visibility=Visibility.Collapsed};
    readonly List<Line> lines=new List<Line>();
    bool setting; // the lines are being filled: not edits
    public event Action Changed; // a line typed in, checked, added or removed
    public event Action Picked;  // a folder picked with "Add folder" (before Changed)
    // rule: a rule's lines (else excluded folders': [Exclude]'s, or with own the folders one rule skips); host: where the
    // lines and "Add folder" go
    public FolderList(Window owner,StackPanel host,bool rule,bool own=false){
        this.owner=owner;this.host=host;this.rule=rule;this.own=own;max=rule || own?RulesFile.MaxFolders:RulesFile.MaxExcluded;
        var face=new StackPanel{Orientation=Orientation.Horizontal};
        face.Children.Add(new TextBlock{Text="",Style=(Style)owner.FindResource("Icon"),FontSize=14,Margin=new Thickness(0,0,8,0)});
        face.Children.Add(new TextBlock{Text=own?T.AddRuleExclude:T.AddFolder,VerticalAlignment=VerticalAlignment.Center});
        add.Content=face;
        AutomationProperties.SetName(add,own?T.AddRuleExclude:T.AddFolder);AutomationProperties.SetAutomationId(add,rule?"AddFolder":own?"AddRuleExclude":"AddExclude");
        fullNote.Text=MainWindow.KeepWords(rule?T.FoldersFull:own?T.RuleExcludedFull:T.ExcludedFull);
        fullNote.SetResourceReference(TextBlock.ForegroundProperty,"TextFillColorSecondaryBrush");
        AutomationProperties.SetAutomationId(fullNote,rule?"FoldersFull":own?"RuleExcludedFull":"ExcludedFull");
        host.Children.Add(add);host.Children.Add(fullNote);
        add.Click+=delegate{Pick();};
    }
    Line Build(Site site){
        var l=new Line{Path=new TextBox{MaxLength=RulesFile.MaxFolder,MinWidth=80,Text=site.Folder},
            Sample=new TextBlock{Text=T.FolderSample,IsHitTestVisible=false,FontStyle=FontStyles.Italic,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(11,0,0,0)},
            Sub=new CheckBox{Content=T.SubfoldersShort,IsChecked=site.Subfolders,MinWidth=0,Margin=new Thickness(12,0,0,0),VerticalAlignment=VerticalAlignment.Center},
            Remove=new Button{Style=(Style)owner.FindResource("Plain"),Width=32,Height=32,Padding=new Thickness(0),Margin=new Thickness(4,0,0,0),VerticalAlignment=VerticalAlignment.Center,
                              Content=new TextBlock{Text="",Style=(Style)owner.FindResource("Icon"),FontSize=12}},
            Status=new TextBlock{TextWrapping=TextWrapping.Wrap,MaxWidth=440,HorizontalAlignment=HorizontalAlignment.Left,FontSize=12,MaxHeight=0},
            GoneText=new TextBlock{Text=MainWindow.KeepWords(T.FolderGone),TextWrapping=TextWrapping.Wrap,FontSize=12},
            Gone=new DockPanel{Margin=new Thickness(0,8,0,0),Visibility=Visibility.Collapsed,MaxWidth=440,HorizontalAlignment=HorizontalAlignment.Left}};
        // an example path while the box is empty
        l.Sample.SetResourceReference(TextBlock.ForegroundProperty,"TextFillColorTertiaryBrush");
        l.Sample.Visibility=site.Folder.Length==0?Visibility.Visible:Visibility.Collapsed;
        l.Status.SetResourceReference(TextBlock.ForegroundProperty,"SystemFillColorCriticalBrush");
        l.GoneText.SetResourceReference(TextBlock.ForegroundProperty,"TextFillColorSecondaryBrush");
        // the path box takes the room there is, up to 360; the check and the button stay beside it
        var row=new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star),MaxWidth=360});
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        Grid.SetColumn(l.Sub,1);Grid.SetColumn(l.Remove,2);
        foreach(UIElement e in new UIElement[]{l.Path,l.Sample,l.Sub,l.Remove})row.Children.Add(e);
        // a folder not found now: the caution sign and the note
        var sign=new Canvas{Width=16,Height=16};
        var dot=new Ellipse{Width=16,Height=16};dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,"SystemFillColorCautionBrush");
        var bar=new System.Windows.Shapes.Rectangle{Width=1.5,Height=5,RadiusX=0.75,RadiusY=0.75};Canvas.SetLeft(bar,7.25);Canvas.SetTop(bar,4);
        var point=new Ellipse{Width=2,Height=2};Canvas.SetLeft(point,7);Canvas.SetTop(point,10.2);
        foreach(var s in new System.Windows.Shapes.Shape[]{bar,point})s.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,"TextOnAccentFillColorPrimaryBrush");
        sign.Children.Add(dot);sign.Children.Add(bar);sign.Children.Add(point);
        var signBox=new Viewbox{Width=12,Height=12,Margin=new Thickness(0,2,8,0),VerticalAlignment=VerticalAlignment.Top,Child=sign};
        DockPanel.SetDock(signBox,Dock.Left);l.Gone.Children.Add(signBox);l.Gone.Children.Add(l.GoneText);
        l.Box=new StackPanel{Margin=new Thickness(0,0,0,8)};
        l.Box.Children.Add(row);l.Box.Children.Add(l.Status);l.Box.Children.Add(l.Gone);
        l.Path.TextChanged+=delegate{l.Sample.Visibility=l.Path.Text.Length==0?Visibility.Visible:Visibility.Collapsed;if(!setting)Changed?.Invoke();};
        l.Sub.Checked+=delegate{if(!setting)Changed?.Invoke();};l.Sub.Unchecked+=delegate{if(!setting)Changed?.Invoke();};
        l.Remove.Click+=delegate{RemoveLine(l);};
        return l;
    }
    void Insert(Line l){lines.Add(l);host.Children.Insert(lines.Count-1,l.Box);}
    string Id(string start,int n){return rule && n==1?start:start+n;}
    // the ids and names after the lines' numbers
    void Number(){
        for(int i=0;i<lines.Count;i++){
            var l=lines[i];int n=i+1;
            string x=own?"RuleExclude":"Exclude",line=own?T.SkipNumber(n):T.FolderNumber(!rule,n);
            AutomationProperties.SetAutomationId(l.Path,Id(rule?"FolderPath":x+"Path",n));AutomationProperties.SetName(l.Path,line);
            AutomationProperties.SetAutomationId(l.Sub,Id(rule?"Subfolders":x+"Subfolders",n));
            AutomationProperties.SetAutomationId(l.Remove,Id(rule?"FolderRemove":x+"Remove",n));AutomationProperties.SetName(l.Remove,T.RemoveNumbered(line));
            AutomationProperties.SetAutomationId(l.Status,Id(rule?"FolderStatus":x+"Status",n));
            AutomationProperties.SetAutomationId(l.GoneText,Id(rule?"FolderGoneText":x+"GoneText",n));
        }
    }
    // at the most lines: no more to add, and why
    // Kept: the [Exclude] lines kept as written and not shown (RulesFile.LoadExcluded's odd), which take numbers too
    int kept;
    public int Kept{get{return kept;}set{kept=value;Room();}}
    void Room(){bool full=lines.Count+kept>=max;add.IsEnabled=!full;fullNote.Visibility=full?Visibility.Visible:Visibility.Collapsed;}
    // the lines for these folders (a rule with none: one, empty)
    public void Set(IList<Site> sites){
        setting=true;
        foreach(var l in lines){host.Children.Remove(l.Box);l.Ticket++;}
        lines.Clear();
        foreach(var s in sites.Count==0 && rule?new[]{new Site("",true)}:sites)Insert(Build(s));
        setting=false;
        Number();Room();
    }
    public int Count{get{return lines.Count;}}
    // the lines as typed, and as a rule or [Exclude] keeps them
    public Site[] Typed(){return lines.Select(l=>new Site(l.Path.Text,l.Sub.IsChecked==true)).ToArray();}
    public Site[] Sites(){return lines.Select(l=>new Site(RulesFile.FolderKey(l.Path.Text.Trim()),l.Sub.IsChecked==true)).ToArray();}
    // every line has a path
    public bool Complete(){return lines.All(l=>l.Path.Text.Trim().Length>0);}
    // what is wrong with each line ("": nothing): a path that is not a full path, or a folder a line above has too
    public string[] Errors(){
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return lines.Select(l=>{string f=l.Path.Text.Trim();return f.Length==0?"":!RulesFile.ValidFolder(f)?T.BadFolder:!seen.Add(RulesFile.FolderKey(f))?T.AlreadyListed:"";}).ToArray();
    }
    // Each line's error in red under it, its box outlined in red (keeps after the first error: what File Explorer goes on
    // using meanwhile), and each valid folder looked for. Off (a rule for every folder): the lines are dimmed and quiet.
    public void Show(bool on,string[] errors,string keeps){
        bool told=false;
        for(int i=0;i<lines.Count;i++){
            var l=lines[i];string error=on?errors[i]:"";
            if(error.Length>0 && !told){error+=keeps;told=true;}
            l.Path.IsEnabled=l.Sub.IsEnabled=l.Remove.IsEnabled=on;
            // an empty line takes no room but stays visible, so UI Automation still finds it
            l.Status.Text=MainWindow.KeepWords(error);AutomationProperties.SetName(l.Status,error);
            l.Status.MaxHeight=error.Length>0?double.PositiveInfinity:0;l.Status.Margin=new Thickness(0,error.Length>0?8:0,0,0);
            MainWindow.Mark(l.Path,error.Length>0);
            string f=l.Path.Text.Trim();
            Look(l,on && errors[i].Length==0 && f.Length>0?RulesFile.FolderKey(f):"");
        }
    }
    // A folder that cannot be found now (a drive not connected) is only a warning: the rule is still saved. Looked up
    // once for each folder a line has, off the window's thread (a network path can take long to answer); an answer for
    // an older folder is dropped. It comes back through the window's dispatcher: the window's first rule is shown before
    // the app runs, when there is no synchronization context to come back to yet.
    void Look(Line l,string folder){
        if(folder==l.Looked)return;
        l.Looked=folder;int ticket=++l.Ticket;
        l.Gone.Visibility=Visibility.Collapsed;
        if(folder.Length==0)return;
        System.Threading.Tasks.Task.Run(()=>System.IO.Directory.Exists(folder)).ContinueWith(t=>owner.Dispatcher.BeginInvoke(new Action(()=>{
            if(ticket==l.Ticket && !t.Result)l.Gone.Visibility=Visibility.Visible;
        })));
    }
    // Windows' folder picker, at the last line's folder: the folder picked goes on a new line, or on a rule's only line
    // when that is empty. Cancelled: nothing changes.
    void Pick(){
        string last=lines.Select(l=>l.Path.Text.Trim()).LastOrDefault(RulesFile.ValidFolder);
        var dialog=new Microsoft.Win32.OpenFolderDialog{Title=own?T.AddRuleExclude:T.AddFolder};
        if(last!=null && System.IO.Directory.Exists(last))dialog.InitialDirectory=last;
        if(dialog.ShowDialog(owner)!=true)return;
        var empty=rule && lines.Count==1 && lines[0].Path.Text.Trim().Length==0?lines[0]:null;
        setting=true;
        if(empty!=null)empty.Path.Text=dialog.FolderName;else Insert(Build(new Site(dialog.FolderName,true)));
        setting=false;
        Number();Room();
        Picked?.Invoke();Changed?.Invoke();
    }
    // A rule's only line is emptied (its check on, as a new line's is). Another line goes, and the focus goes on to the
    // line that takes its place, the one above, or "Add folder".
    void RemoveLine(Line l){
        if(rule && lines.Count==1){setting=true;l.Path.Text="";l.Sub.IsChecked=true;setting=false;l.Path.Focus();}
        else{
            int at=lines.IndexOf(l);
            host.Children.Remove(l.Box);lines.RemoveAt(at);l.Ticket++;
            Number();
            (at<lines.Count?lines[at].Remove:at>0?lines[at-1].Remove:(UIElement)add).Focus();
        }
        Room();Changed?.Invoke();
    }
}

public partial class MainWindow : Window {
    public static readonly DependencyProperty IsNarrowProperty=DependencyProperty.Register(nameof(IsNarrow),typeof(bool),typeof(MainWindow));
    public bool IsNarrow{get{return (bool)GetValue(IsNarrowProperty);}set{SetValue(IsNarrowProperty,value);}}
    readonly ObservableCollection<RuleItem> rules=new ObservableCollection<RuleItem>(); // in the list's order, which is saved
    readonly ObservableCollection<object> rows=new ObservableCollection<object>();     // what the list shows: folder lines and rules
    readonly HashSet<string> folded=new HashSet<string>(StringComparer.OrdinalIgnoreCase); // the folded folder lines' keys: not kept, the app opens with all unfolded
    readonly List<ItemEntry> items=new List<ItemEntry>(); // the items painted directly, in the file's order
    string lastColor; // [Menu] LastColor: the colour last painted with directly, which a new item takes
    // [Exclude]: the folders the rules for every folder do not paint in, as last read or saved (one that is not a full
    // path as written); excludeTyped: their lines as typed, kept while they are not valid, as a rule's draft is
    List<Site> excluded=new List<Site>(); Site[] excludeTyped;
    readonly ExcludeRow excludeRow=new ExcludeRow(); // their line in the list
    // odd: the [Exclude] lines File Explorer cannot read (RulesFile.LoadExcluded's odd: folder and Subfolders as written),
    // shown under the excluded folders; oddGone: those removed here and not written yet
    // (with nth: which of the lines written alike it was, from 0)
    List<string[]> odd=new List<string[]>(); List<(string[] line,int nth)> oddGone=new List<(string[] line,int nth)>();
    DispatcherTimer rereadTimer; // see Flush
    FolderList folderList, excludeList, skipList; // the lines of the rule's folders, of the excluded folders, and of the folders the rule skips
    RuleItem current; ItemEntry currentItem; // what the editor shows: a rule or an item (or neither)
    bool excluding; // or the excluded folders
    // the row that stands for it: the rule's line chosen last (a rule for several folders has one under each of them),
    // the item's, or the excluded folders'
    object spot;
    object Selected{get{return current!=null?(spot is RuleCopy c && current.Owns(c)?c:(object)current):currentItem!=null?(object)currentItem:excluding?excludeRow:null;}}
    bool loading;  // the editor is being filled from a rule: its change events are not edits
    bool editing;  // narrow window: the editor page is shown instead of the list
    bool rulesDirty, itemsDirty, excludeDirty; // changes not written yet
    bool saveFailed; // the last write failed: the state lines say so until a write succeeds
    // rules.ini as this window last took it in or wrote it: Flush compares with it to tell this window's changes from
    // those made elsewhere since (by the new-rule window or File Explorer's menu)
    RulesFile.Snapshot onDisk;
    object deleted; int deletedAt; // what Undo puts back: a rule or an item, and its place
    readonly DispatcherTimer saveTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(300)};

    T2 Find<T2>(string id) where T2:FrameworkElement { return (T2)FindName(id); }
    static Color Wpf(int c){return Color.FromRgb((byte)ColorMath.R(c),(byte)ColorMath.G(c),(byte)ColorMath.B(c));}
    static int ParseColor(string value){return Convert.ToInt32(value.Substring(1),16);}
    static string HexOf(int c){return String.Format("#{0:X2}{1:X2}{2:X2}",ColorMath.R(c),ColorMath.G(c),ColorMath.B(c));}
    internal static Brush BrushOf(string hex){return RulesFile.ValidColor(hex)?(Brush)new SolidColorBrush(Wpf(ParseColor(hex))):Brushes.Transparent;}
    // a painted row's background: back alone, or (a valid end) back to end left to right or (down) top to bottom, as
    // File Explorer paints a gradient; step: the state's (ColorMath.Shade) for both colours
    internal static Brush FillOf(string back,string end,bool down,int step=0){
        if(!RulesFile.ValidColor(back))return Brushes.Transparent;
        Color start=Wpf(ColorMath.Shade(ParseColor(back),step));
        if(!RulesFile.ValidColor(end))return new SolidColorBrush(start);
        return new LinearGradientBrush(start,Wpf(ColorMath.Shade(ParseColor(end),step)),new Point(0,0),down?new Point(0,1):new Point(1,0));
    }
    // a half of a two-colour chip: its text colour, or that theme's in File Explorer ("" text)
    internal static Brush ChipText(string hex,bool dark){return BrushOf(hex.Length>0?hex:dark?"#FFFFFF":"#000000");}
    // The empty state's line about File Explorer's menu. Since the Windows update of November 2026 File Explorer's first
    // menu shows 추가 옵션 표시 (and FileTint under it) only when Windows Settings > 개인 설정 > 상황에 맞는 메뉴 >
    // 더 많은 옵션 표시 is on, kept as below. When it is off, or cannot be read, the line says Shift and a right-click,
    // which opens the full menu either way, with a link to that page.
    void ShowFirstMenu(){
        bool shown;
        using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\ContextMenu\Preferences\ShowMore"))
            shown=key?.GetValue("Enabled") is int on && on==1;
        FirstBody.Text=KeepWords(T.FirstBody+"\n\n"+(shown?T.FirstMenu:T.FirstMenuShift));
        FirstBody.Margin=new Thickness(0,0,0,shown?24:8);
        OpenMenuSettingsLine.Visibility=shown?Visibility.Collapsed:Visibility.Visible;
    }
    // The rule list's width in a wide window, as last dragged at its edge: kept for the next start in
    // HKEY_CURRENT_USER\Software\FileTint ListWidth (device-independent pixels), which uninstalling with the rules removes
    double listWidth=SavedListWidth();
    static double SavedListWidth(){
        using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\FileTint"))
            return key?.GetValue("ListWidth") is int w && w>=260?w:370; // at first wide enough for the title row on one line
    }
    void KeepListWidth(){
        if(IsNarrow || !LeftColumn.Width.IsAbsolute || LeftColumn.Width.Value==listWidth)return;
        listWidth=LeftColumn.Width.Value;
        using(var key=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\FileTint"))
            key.SetValue("ListWidth",(int)Math.Round(listWidth),Microsoft.Win32.RegistryValueKind.DWord);
    }
    // One column or two, as chosen with the buttons beside the list's title (or on the editor page's crumb line): kept in
    // HKEY_CURRENT_USER\Software\FileTint Columns (1 or 2; two at first). A window narrower than 760 shows one column
    // whatever was chosen, its two-column button dimmed; with no rules or items yet there is nothing to choose
    bool oneColumn=SavedColumns()==1;
    bool showingView; // the view buttons are being set to what is shown: their Checked events are not choices
    static int SavedColumns(){
        using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\FileTint"))
            return key?.GetValue("Columns") is int c && c==1?1:2;
    }
    void ShowView(bool narrow,bool tooNarrow,bool onList){
        showingView=true;
        ViewTwo.IsChecked=CrumbTwo.IsChecked=!narrow;ViewOne.IsChecked=CrumbOne.IsChecked=narrow;
        showingView=false;
        ViewTwo.IsEnabled=CrumbTwo.IsEnabled=!tooNarrow;
        ViewTwo.ToolTip=CrumbTwo.ToolTip=tooNarrow?T.WidenForTwo:T.TwoColumns;
        // UI Automation finds the pair that is shown
        AutomationProperties.SetAutomationId(ViewTwo,onList?"ViewTwo":"ViewTwoHidden");AutomationProperties.SetAutomationId(ViewOne,onList?"ViewOne":"ViewOneHidden");
        AutomationProperties.SetAutomationId(CrumbTwo,onList?"ViewTwoHidden":"ViewTwo");AutomationProperties.SetAutomationId(CrumbOne,onList?"ViewOneHidden":"ViewOne");
    }
    // A view button's change slides for 0.25 s, with Windows' easing for panes that come and go, or is instant when
    // Windows' animation effects are off. Two columns to one: the editor goes out on the right as the list widens, and the
    // list page is shown. One to two: from the list page the list narrows as the editor comes in from the right; from the
    // editor page the list comes in from the left. A pane that comes or goes keeps its width, so it moves and does not
    // reflow; a change of window size during the slide ends it.
    static readonly DependencyProperty SlideProperty=DependencyProperty.Register("Slide",typeof(double),typeof(MainWindow),
        new PropertyMetadata(0.0,(d,e)=>((MainWindow)d).SlideStep((double)e.NewValue)));
    bool sliding; int slideId; double slideFrom,slideTo,marginFrom,marginTo; // the list's width and right margin
    void SetView(bool one){
        EndSlide();
        oneColumn=one;
        using(var key=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\FileTint"))
            key.SetValue("Columns",one?1:2,Microsoft.Win32.RegistryValueKind.DWord);
        bool onEditor=IsNarrow && editing,focusList=CrumbTwo.IsKeyboardFocusWithin,empty=rules.Count==0 && items.Count==0;
        if(one)editing=false;
        double all=((FrameworkElement)Content).ActualWidth;
        if(!SystemParameters.ClientAreaAnimation || all<=0 || IsNarrow==(ActualWidth<760 || one && !empty)){Layout();if(focusList)ViewTwo.Focus();return;}
        marginFrom=marginTo=16;
        if(one){
            slideFrom=LeftColumn.ActualWidth;slideTo=all;marginTo=24;
            RightPane.Width=RightPane.ActualWidth;RightPane.HorizontalAlignment=HorizontalAlignment.Left;
            ShowView(true,false,true);
        }else{
            Layout(); // as it ends
            slideTo=Math.Min(listWidth,Math.Max(260,ActualWidth-500));
            if(onEditor){slideFrom=0;LeftPane.Width=slideTo-LeftPane.Margin.Left-LeftPane.Margin.Right;LeftPane.HorizontalAlignment=HorizontalAlignment.Right;}
            else{slideFrom=all;marginFrom=24;RightPane.Width=all-slideTo;RightPane.HorizontalAlignment=HorizontalAlignment.Left;}
            if(focusList)ViewTwo.Focus();
        }
        LeftColumn.MinWidth=0;LeftColumn.MaxWidth=double.PositiveInfinity;ListSplitter.Visibility=Visibility.Collapsed;
        sliding=true;SlideStep(0);
        int id=++slideId;
        var run=new DoubleAnimationUsingKeyFrames();
        run.KeyFrames.Add(new DiscreteDoubleKeyFrame(0,KeyTime.FromTimeSpan(TimeSpan.Zero)));
        run.KeyFrames.Add(new SplineDoubleKeyFrame(1,KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(250)),new KeySpline(0.1,0.9,0.2,1)));
        run.Completed+=delegate{if(id==slideId)EndSlide();};
        BeginAnimation(SlideProperty,run);
    }
    void SlideStep(double p){
        if(!sliding)return;
        LeftColumn.Width=new GridLength(slideFrom+(slideTo-slideFrom)*p);
        LeftPane.Margin=new Thickness(24,16,marginFrom+(marginTo-marginFrom)*p,16);
    }
    void EndSlide(){
        if(!sliding)return;
        sliding=false;slideId++;
        BeginAnimation(SlideProperty,null);
        foreach(var pane in new FrameworkElement[]{LeftPane,RightPane}){pane.ClearValue(WidthProperty);pane.ClearValue(HorizontalAlignmentProperty);}
        Layout();
    }
    // "Add rule" and "Paint directly" go under the title when the list is too narrow for the title, the view buttons, the
    // globe and info buttons and them on one line (the buttons' width less the last one's 8 on the right). In the
    // narrowest list, a long title (German's) leaves 4 rather than 8 before the globe and info buttons
    void WrapHead(){
        // the info button is as wide as the globe; its own width says less when the column it is in is too narrow for it
        double head=ListTitle.ActualWidth+ViewChoice.Margin.Left+ViewChoice.ActualWidth+2*LanguageChoice.ActualWidth;
        double gap=ListHead.ActualWidth<head+16?4:8;
        LanguageChoice.Margin=AboutChoice.Margin=new Thickness(gap,0,0,0);
        bool wrap=ListHead.ActualWidth<head+2*gap+12+AddButtons.ActualWidth-8;
        Grid.SetRow(AddButtons,wrap?1:0);Grid.SetColumn(AddButtons,wrap?0:4);Grid.SetColumnSpan(AddButtons,wrap?5:1);
        AddButtons.HorizontalAlignment=wrap?HorizontalAlignment.Left:HorizontalAlignment.Right;
        AddButtons.Margin=new Thickness(0,wrap?8:0,-8,-8);
    }
    // WPF breaks Korean lines between any two syllables ("칠합|니다"); a word joiner between the syllables of a word
    // leaves the spaces as the only places to break, as Korean text is usually set
    internal static string KeepWords(string text){
        if(!T.Ko)return text;
        var b=new System.Text.StringBuilder(text.Length*2);
        for(int i=0;i<text.Length;i++){
            b.Append(text[i]);
            if(i+1<text.Length && !char.IsWhiteSpace(text[i]) && !char.IsWhiteSpace(text[i+1]) && (Hangul(text[i]) || Hangul(text[i+1])))b.Append('⁠');
        }
        return b.ToString();
    }
    static bool Hangul(char c){return c>='가' && c<='힣';}
    // a rule with no conditions yet and nothing wrong in it (a new one): it waits for them (RuleItem.Fresh)
    static bool Blank(Rule r){return !r.Exists() && RulesFile.ValidColor(r.Color) && (r.Text.Length==0 || RulesFile.ValidColor(r.Text)) && r.Excluded.All(s=>RulesFile.ValidFolder(s.Folder));}
    static bool Valid(Rule r){return RulesFile.ValidColor(r.Color) && r.Exists() && (r.Text.Length==0 || RulesFile.ValidColor(r.Text)) && (r.Folder.Length==0 || RulesFile.ValidFolder(r.Folder)) && r.More.All(s=>RulesFile.ValidFolder(s.Folder)) &&
                                  r.Excluded.All(s=>RulesFile.ValidFolder(s.Folder));}

    // args: what File Explorer's menu opened the app for (HandleArgs); first: rules.ini as the app read it at its start
    internal MainWindow(string[] args,RulesFile.Snapshot first){
        InitializeComponent();
        ShowText();
        foreach(var e in first.Rules)rules.Add(Track(new RuleItem(e.Name,e.Enabled,e.Rule.Copy()){Problem=!Valid(e.Rule),Fresh=Blank(e.Rule)}));
        foreach(var it in first.Items)items.Add(new ItemEntry(it.Copy()));
        lastColor=first.Last;onDisk=first;
        excluded=first.Exclude.ToList();excludeRow.Count=excluded.Count;
        RuleList.ItemContainerStyleSelector=new RowStyle((Style)RuleList.FindResource("RuleLine"),(Style)RuleList.FindResource("FolderLine"),(Style)RuleList.FindResource("ExcludeLine"));
        // a rule's lines under its other folders look as its own line does
        RuleList.Resources[new DataTemplateKey(typeof(RuleCopy))]=RuleList.Resources[new DataTemplateKey(typeof(RuleItem))];
        folderList=new FolderList(this,WhereLines,true);excludeList=new FolderList(this,ExcludeLines,false);skipList=new FolderList(this,RuleExcludeLines,false,true);
        odd=first.ExcludeOdd.ToList();ShowOdd();
        OddClear.Click+=delegate{RemoveOdd(null);};
        RuleList.ItemsSource=rows;Rebuild();
        HookPicker();HookEditor();HookList();HookItems();
        saveTimer.Tick+=delegate{Flush();};
        // a change that cannot be written: asked whether to close without it (No, the default, keeps the window and the change)
        Closing+=(s,e)=>{
            string error=Flush(false);
            if(error!=null)e.Cancel=!MessageWindow.Ask(this,T.SaveFailed,error+"\n\n"+T.CloseUnsaved,T.CloseWithoutSaving,T.KeepOpen);
        };
        SizeChanged+=delegate{Layout();};
        ListSplitter.DragCompleted+=delegate{KeepListWidth();};
        ListSplitter.KeyUp+=(s,e)=>{if(e.Key==Key.Left || e.Key==Key.Right)KeepListWidth();};
        foreach(var b in new[]{ViewTwo,CrumbTwo})b.Checked+=delegate{if(!showingView)SetView(false);};
        foreach(var b in new[]{ViewOne,CrumbOne})b.Checked+=delegate{if(!showingView)SetView(true);};
        ListHead.SizeChanged+=delegate{WrapHead();};AddButtons.SizeChanged+=delegate{WrapHead();};
        RightPane.SizeChanged+=delegate{StackColors();};
        SourceInitialized+=delegate{HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(Message);Program.Mark(this,Program.SettingsMark);Program.FollowGrey(this);};
        // back from Windows Settings, the line about File Explorer's menu follows what was set there
        Activated+=delegate{if(EmptyState.Visibility==Visibility.Visible)ShowFirstMenu();};
        OpenMenuSettings.Click+=delegate{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:personalization-contextmenu"){UseShellExecute=true});};
        ChangeLimits.Click+=delegate{EditLimits();};
        LanguageButton.Click+=delegate{PickLanguage(LanguageButton);};FirstLanguageButton.Click+=delegate{PickLanguage(FirstLanguageButton);};
        // a click on the button while the popup is open closes it (as any click outside it does), and does not reach the
        // button, which would open it again
        foreach(var b in new[]{AboutButton,FirstAboutButton})b.Click+=delegate{AboutPopup.PlacementTarget=b;AboutPopup.IsOpen=true;b.IsHitTestVisible=false;};
        AboutPopup.Closed+=delegate{Dispatcher.BeginInvoke(new Action(()=>AboutButton.IsHitTestVisible=FirstAboutButton.IsHitTestVisible=!AboutPopup.IsOpen),DispatcherPriority.Input);};
        SizeChanged+=delegate{AboutPopup.IsOpen=false;};LocationChanged+=delegate{AboutPopup.IsOpen=false;}; // it would stay where it was
        AboutPopup.Opened+=delegate{Keyboard.Focus(NewVersions);};
        AboutPopup.Child.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){AboutPopup.IsOpen=false;AboutPopup.PlacementTarget.Focus();e.Handled=true;}};
        NewVersions.Click+=delegate{
            AboutPopup.IsOpen=false;string url="https://github.com/sparkmin/filetint/releases/latest";
            try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url){UseShellExecute=true});}
            catch(Win32Exception){MessageWindow.Tell(this,T.NewVersions,T.NoBrowser+"\n\n"+url);} // no browser, or one this PC does not allow
        };
        ShowEntry(rows.FirstOrDefault(r=>!(r is FolderRow)),false);
        Refresh();LookUp();
        if(args.Length>0)Loaded+=delegate{HandleArgs(args);};
    }

    void ShowText(){
        if(T.Font!=null)FontFamily=new FontFamily(T.Font);
        Resources["PreviewFont"]=new FontFamily(T.PreviewFont);
        foreach(var b in new[]{LanguageButton,FirstLanguageButton}){AutomationProperties.SetName(b,T.LanguageButton);b.ToolTip=T.LanguageButton;}
        foreach(var b in new[]{AboutButton,FirstAboutButton}){AutomationProperties.SetName(b,T.AboutFileTint);b.ToolTip=T.AboutFileTint;}
        AboutVersion.Text="FileTint "+typeof(MainWindow).Assembly.GetName().Version.ToString(3);NewVersionsLabel.Text=T.NewVersions;
        AutomationProperties.SetHelpText(NewVersions,AboutVersion.Text); // the link gets the focus, not the version: a screen reader can say it with the link
        Title=T.Title;ListTitle.Text=T.Rules;AddLabel.Text=AddFirstLabel.Text=T.Add;
        AutomationProperties.SetName(AddButton,T.Add);AutomationProperties.SetName(AddFirst,T.Add);MenuHint.Text=KeepWords(T.MenuHint);
        UndoButton.Content=T.Undo;UndoButton.ToolTip=T.Undo+" (Ctrl+Z)";AutomationProperties.SetName(CloseUndo,T.Close);
        BackButton.Content=T.Rules;RuleNameLabel.Text=T.RuleName;AutomationProperties.SetName(RuleName,T.RuleName);
        AutomationProperties.SetName(More,T.More);
        WhereTitle.Text=T.Where;AllFolders.Content=T.AllFolders;OneFolder.Content=T.TheseFolders;
        ExcludeTitle.Text=T.ExcludeTitle;ExcludeNote.Text=KeepWords(T.ExcludeNote);
        RuleExcludeTitle.Text=T.RuleExcludeTitle;RuleExcludeNote.Text=KeepWords(T.RuleExcludeNote);
        OddNote.Text=KeepWords(T.OddNote);OddClearLabel.Text=T.RemoveAll;
        ConditionsTitle.Text=T.Conditions;ConditionsNote.Text=KeepWords(T.ConditionsNote);
        UseKind.Content=T.Kind;UseName.Content=T.Name;WithExt.Content=T.WithExt;WithExtNote.Text=KeepWords(T.WithExtNote);MatchCase.Content=T.MatchCase;MatchCaseNote.Text=KeepWords(T.MatchCaseNote);UseExt.Content=T.Ext;
        UseDate.Content=new TextBlock{Text=T.Date,TextWrapping=TextWrapping.Wrap};AutomationProperties.SetName(UseDate,T.Date);UseSize.Content=T.Size; // "Fecha de modificación" takes two lines
        Keyword.Label(T.Name);Keyword.Placeholder=T.NamePlaceholder;
        Extensions.Label(T.Ext);Extensions.Placeholder=T.ExtPlaceholder;
        // an extension is kept without its leading dots and in small letters, and shown with one dot
        Extensions.Normalize=s=>s.TrimStart('.').Trim().ToLowerInvariant();Extensions.Show=s=>"."+s;
        AutomationProperties.SetName(KindBox,T.KindBoxName);AutomationProperties.SetName(MatchBox,T.MatchBoxName);
        var kindItems=new[]{FilesOnly,FoldersOnly};var matchItems=new[]{MatchContains,MatchStart,MatchExact};
        for(int i=0;i<2;i++){kindItems[i].Content=T.Kinds[i];AutomationProperties.SetAutomationId(kindItems[i],kindItems[i].Name);}
        for(int i=0;i<3;i++){matchItems[i].Content=T.Matches[i];AutomationProperties.SetAutomationId(matchItems[i],matchItems[i].Name);}
        KindBox.MinWidth=T.Fit(112,136,164);MatchBox.MinWidth=T.Fit(144,132,144);
        AutomationProperties.SetName(Days,T.DaysName);AutomationProperties.SetName(Days2,T.Days2Name);
        AutomationProperties.SetName(DateMode,T.DateModeName);
        ByCount.Content=T.ByCount;ByDay.Content=T.ByDay;
        AutomationProperties.SetName(Day1,T.Day1Name);AutomationProperties.SetName(Day2,T.Day2Name);
        foreach(var pick in new[]{Day1Pick,Day2Pick}){AutomationProperties.SetName(pick,T.PickDay);pick.ToolTip=T.PickDay;}
        AutomationProperties.SetName(SizeValue,T.SizeValueName);AutomationProperties.SetName(SizeValue2,T.SizeValue2Name);
        AutomationProperties.SetName(SizeUnit,T.SizeUnitName);AutomationProperties.SetName(SizeMode,T.SizeModeName);
        var dateItems=new[]{DateWithin,DateBefore,DateBetween};var sizeItems=new[]{SizeAtLeast,SizeAtMost,SizeBetween};
        for(int i=0;i<3;i++){
            dateItems[i].Content=T.DateModes[i];sizeItems[i].Content=T.SizeModes[i];
            foreach(var item in new[]{dateItems[i],sizeItems[i],(ComboBoxItem)SizeUnit.Items[i]})AutomationProperties.SetAutomationId(item,item.Name);
        }
        DateMode.MinWidth=T.Fit(156,124,156);SizeMode.MinWidth=T.Fit(92,124,92);
        ColorTitle.Text=T.ColorTitle;ColorSpaceLabel.Text=T.ColorSpace;TargetLabel.Text=T.Editing;EditBack.Content=EditDarkBack.Content=T.Background;EditText.Content=EditDarkText.Content=T.TextColor;
        ThemeText.Content=DarkThemeText.Content=T.ThemeText;ThemeTextNote.Text=KeepWords(T.ThemeTextNote);DarkThemeTextNote.Text=KeepWords(T.DarkThemeTextNote);PreviewLabel.Text=T.Preview;PreviewNote.Text=KeepWords(T.PreviewNote);
        LightTitle.Text=T.LightTheme;DarkTitle.Text=T.DarkTheme;UseDark.Content=T.UseDark;
        UseGradient.Content=T.Gradient;GradientAcross.Content=T.Horizontal;GradientDown.Content=T.Vertical;EditEnd.Content=EditDarkEnd.Content=T.EndColor;
        AutomationProperties.SetName(EndHex,T.EndHexName);AutomationProperties.SetName(DarkEndHex,T.DarkEndHexName);
        AutomationProperties.SetName(EditDarkEnd,T.DarkTheme+" "+T.EndColor);
        AutomationProperties.SetName(Hex,T.HexName);AutomationProperties.SetName(TextHex,T.TextHexName);
        AutomationProperties.SetName(DarkHex,T.DarkHexName);
        AutomationProperties.SetName(DarkTextHex,T.DarkTextHexName);
        AutomationProperties.SetName(EditDarkBack,T.DarkTheme+" "+T.Background);AutomationProperties.SetName(EditDarkText,T.DarkTheme+" "+T.TextColor);
        AutomationProperties.SetName(DarkThemeText,T.DarkTheme+" "+T.ThemeText);
        AutomationProperties.SetName(Picker,T.PickerName);AutomationProperties.SetName(RingKey,T.RingName);AutomationProperties.SetName(SquareKey,T.SquareName);
        // "Date modified" needs a wider column than "수정한 날짜"
        double dateWidth=T.Fit(80,96,80);
        foreach(var t in new[]{LightTopTime,LightTime,LightPickedTime,LightBottomTime,DarkTopTime,DarkTime,DarkPickedTime,DarkBottomTime}){t.Text=T.PreviewTime;t.Width=dateWidth;}
        LightNameHead.Text=DarkNameHead.Text=FirstNameHead.Text=T.ColumnName;LightDateHead.Text=DarkDateHead.Text=FirstDateHead.Text=T.Date;
        ((FrameworkElement)LightDateHead.Parent).Width=((FrameworkElement)DarkDateHead.Parent).Width=dateWidth;
        FirstTitle.Text=T.FirstTitle;OpenMenuSettingsLabel.Text=T.OpenMenuSettings;ShowFirstMenu();
        ChangeLimitsLabel.Text=T.ChangeLimits;
        AddMoreLabel.Text=T.AddMore;AutomationProperties.SetName(AddMore,T.AddMore);AutomationProperties.SetName(ListSplitter,T.ListWidth);
        AutomationProperties.SetName(ViewTwo,T.TwoColumns);AutomationProperties.SetName(CrumbTwo,T.TwoColumns);
        AutomationProperties.SetName(ViewOne,T.OneColumn);AutomationProperties.SetName(CrumbOne,T.OneColumn);ViewOne.ToolTip=CrumbOne.ToolTip=T.OneColumn;
        ItemCaption.Text=T.ChosenItem;ShowInExplorerLabel.Text=T.ShowInExplorer;AutomationProperties.SetName(ShowInExplorer,T.ShowInExplorer);AutomationProperties.SetName(ItemMore,T.More);
        MissingText.Text=KeepWords(T.MissingText);MissingNote.Text=KeepWords(T.MissingNote);RemoveMissing.Content=T.RemoveFromList;
        MethodTitle.Text=T.HowToPaint;PaintThis.Content=T.PaintThis;DontPaint.Content=T.DontPaint;FollowTitle.Text=T.Follow;
        string[] icons={"DocIcon","SheetIcon","TextIcon"};
        for(int i=0;i<3;i++){
            var row=new DockPanel{Height=24};
            var time=new TextBlock{Text=T.FirstTimes[i],Width=152,Padding=new Thickness(8,0,0,0),Style=(Style)FindResource("PreviewText")};
            var icon=new Image{Source=(ImageSource)FindResource(icons[i]),Width=16,Height=16,Margin=new Thickness(8,0,8,0)};
            var name=new TextBlock{Text=T.FirstNames[i],Style=(Style)FindResource("PreviewText")};
            DockPanel.SetDock(time,Dock.Right);row.Children.Add(time);row.Children.Add(icon);row.Children.Add(name);
            if(i==1){row.Background=BrushOf(RulesFile.DefaultColor);time.Foreground=name.Foreground=Brushes.Black;}
            else{name.SetResourceReference(TextBlock.ForegroundProperty,"TextFillColorPrimaryBrush");time.SetResourceReference(TextBlock.ForegroundProperty,"TextFillColorSecondaryBrush");}
            FirstRows.Children.Add(row);
        }
    }

    RuleItem Track(RuleItem item){
        item.PropertyChanged+=(s,e)=>{if(e.PropertyName==nameof(RuleItem.Enabled)){ScheduleSave();Refresh();}};
        return item;
    }
    // The list, the empty state, and which "Add" button UI Automation finds (only the visible one carries the id).
    void Refresh(){
        bool empty=rules.Count==0 && items.Count==0,tree=items.Count>0 || rules.Any(r=>r.Saved.Folder.Length>0);
        int on=rules.Count(r=>r.Enabled);
        ListCaption.Text=KeepWords(items.Count>0?T.ItemsCaption:tree?T.Scope:T.Order)+
            (empty?"":"\n"+(items.Count>0?T.CountWithItems(on,rules.Count,items.Count):T.Count(on,rules.Count)));
        int maxRules=RulesFile.MaxRules,maxItems=RulesFile.MaxItems;
        LimitsText.Text=KeepWords(T.LimitsLine(rules.Count,maxRules,items.Count,maxItems));
        AddButton.IsEnabled=rules.Count<maxRules;AddMore.IsEnabled=items.Count<maxItems;
        Layout();
    }
    // "Change limits": the limits the dialog wrote, for this window, File Explorer and the new-rule window. The rules and
    // items past the old limit are read now, and changes not written for being over it are written (and Flush says so if
    // they still cannot be).
    void EditLimits(){
        var dialog=new LimitsWindow(()=>rules.Count,()=>items.Count){Owner=this};
        if(dialog.ShowDialog()!=true)return;
        Reload();Refresh();
        // File Explorer reads the rules and items again, as many as the limits now say (a save that is written says so too)
        if(!(rulesDirty || itemsDirty || excludeDirty) || Flush()!=null)RulesFile.Announce(false);
    }
    // The globe button's menu: Windows' language (no choice kept), then each language in its own name, the one chosen
    // checked. A choice is kept in HKEY_CURRENT_USER\Software\FileTint SettingsLanguage (which uninstalling with the rules
    // removes); another than the one kept opens the app again with it (its text, and with a language picked, times in
    // that language's ways: Program.UseLanguage), closing this window as closing it would (a change that cannot be
    // written is asked about first, and No keeps the window and the choice).
    void PickLanguage(Button under){
        var menu=new ContextMenu{PlacementTarget=under,Placement=PlacementMode.Bottom};
        foreach(string code in new[]{""}.Concat(T.Languages)){
            var item=new MenuItem{Header=code.Length==0?T.FollowWindows():T.NameOf(code),IsCheckable=true,IsChecked=code==T.Picked}; // checkable: a screen reader says which is checked
            AutomationProperties.SetAutomationId(item,"Language-"+(code.Length==0?"windows":code));
            item.Click+=delegate{Dispatcher.BeginInvoke(new Action(()=>PickLanguage(code)));};
            menu.Items.Add(item);
            if(code.Length==0)menu.Items.Add(new Separator());
        }
        menu.IsOpen=true;
    }
    void PickLanguage(string code){
        if(code==T.Picked)return;
        Program.ReopenIn=code;Close();
        if(IsVisible)Program.ReopenIn=null; // kept open
    }
    void Layout(){
        EndSlide();
        bool empty=rules.Count==0 && items.Count==0,tooNarrow=ActualWidth>0 && ActualWidth<760,narrow=tooNarrow || oneColumn && !empty;
        IsNarrow=narrow;
        if(empty || Selected==null)editing=false;
        bool list=!narrow || !editing,editor=!narrow || editing;
        if(narrow && empty){list=false;editor=true;} // nothing yet: the first-rule page, as in a wide window
        // a wide window: the list as wide as it was dragged, kept between 260 and the window less 500 for the editor
        LeftColumn.MinWidth=narrow?0:260;LeftColumn.MaxWidth=narrow?double.PositiveInfinity:Math.Max(260,ActualWidth-500);
        LeftColumn.Width=list?(narrow?new GridLength(1,GridUnitType.Star):new GridLength(listWidth)):new GridLength(0);
        ListSplitter.Visibility=narrow?Visibility.Collapsed:Visibility.Visible;
        RightColumn.Width=editor?new GridLength(1,GridUnitType.Star):new GridLength(0);
        LeftPane.Visibility=list?Visibility.Visible:Visibility.Collapsed;
        LeftPane.Margin=narrow?new Thickness(24,16,24,16):new Thickness(24,16,16,16);
        RightPane.Visibility=editor?Visibility.Visible:Visibility.Collapsed;
        RightPane.BorderThickness=narrow?new Thickness(0):new Thickness(1,1,0,0);
        RightPane.CornerRadius=narrow?new CornerRadius(0):new CornerRadius(8,0,0,0);
        Crumb.Visibility=narrow?Visibility.Visible:Visibility.Collapsed;
        // the crumb line already names the excluded folders' page
        ExcludeTitle.Visibility=narrow?Visibility.Collapsed:Visibility.Visible;ExcludeNote.Margin=new Thickness(0,narrow?0:8,0,0);
        RuleName.Width=narrow?210:320;
        // a narrow window puts the name chips under the comparison box, across the whole line
        Grid.SetRow(Keyword,narrow?1:0);Grid.SetColumn(Keyword,narrow?0:1);Grid.SetColumnSpan(Keyword,narrow?2:1);
        Keyword.Margin=narrow?new Thickness(0,8,0,0):new Thickness(8,0,0,0);
        bool first=empty;
        EmptyState.Visibility=empty?Visibility.Visible:Visibility.Collapsed;
        EditorScroll.Visibility=empty?Visibility.Collapsed:Visibility.Visible;
        AddButton.Visibility=AddMore.Visibility=ViewChoice.Visibility=LimitsLine.Visibility=first?Visibility.Collapsed:Visibility.Visible;
        AutomationProperties.SetAutomationId(AddButton,first?"AddHidden":"Add");
        AutomationProperties.SetAutomationId(AddFirst,first?"Add":"AddFirstHidden");
        // the list (and its globe and info buttons) not shown: those beside "Add rule", which then carry the ids
        bool firstGlobe=empty && !list;
        FirstLanguageChoice.Visibility=FirstAboutChoice.Visibility=firstGlobe?Visibility.Visible:Visibility.Collapsed;
        AutomationProperties.SetAutomationId(FirstLanguageButton,firstGlobe?"LanguageButton":"LanguageButtonHidden");
        AutomationProperties.SetAutomationId(LanguageButton,firstGlobe?"LanguageButtonHidden":"LanguageButton");
        AutomationProperties.SetAutomationId(FirstAboutButton,firstGlobe?"AboutButton":"AboutButtonHidden");
        AutomationProperties.SetAutomationId(AboutButton,firstGlobe?"AboutButtonHidden":"AboutButton");
        ShowView(narrow,tooNarrow,list && !empty);
        StackColors();
    }
    // a narrow editor puts the colour fields under the picker: below the width that holds the picker and a whole
    // target row (the theme's step in, radio and label, swatch, code box) side by side; "Background" is longer than
    // "행 배경색"
    void StackColors(){
        bool stack=RightPane.ActualWidth>0 && RightPane.ActualWidth<T.Fit(672,688,672);
        Grid.SetRow(FieldColumn,stack?1:0);Grid.SetColumn(FieldColumn,stack?0:1);
        // under the picker, the fields are as wide as their longest text, at most the card: a longer one takes more lines
        var columns=((Grid)FieldColumn.Parent).ColumnDefinitions;
        columns[stack?0:1].Width=new GridLength(1,GridUnitType.Star);columns[stack?1:0].Width=GridLength.Auto;
        FieldColumn.HorizontalAlignment=stack?HorizontalAlignment.Left:HorizontalAlignment.Stretch;
        PickerColumn.Margin=stack?new Thickness(0,0,0,24):new Thickness(0,0,28,0);
    }

    // ---- list

    void HookList(){
        AddButton.Click+=delegate{AddRule();};
        AddFirst.Click+=delegate{AddRule();};
        UndoButton.Click+=delegate{UndoDelete();};
        CloseUndo.Click+=delegate{HideUndo();};
        BackButton.Click+=delegate{editing=false;Layout();FocusSelected();};
        RuleList.SelectionChanged+=delegate{
            // a folder line is not a rule (a click, the arrow keys and UI Automation can still select it): the rule being
            // edited stays selected, unless it is in a folded folder
            if(RuleList.SelectedItem is FolderRow){RuleList.SelectedItem=rows.Contains(Selected)?Selected:null;return;}
            // a rule's line under any of its folders: the rule, that line standing for it
            if(RuleList.SelectedItem is RuleItem || RuleList.SelectedItem is RuleCopy){
                var row=RuleList.SelectedItem;var item=RuleOf(row);
                if(item!=current)ShowRule(item);
                spot=row;MarkHeld();
            }
            else if(RuleList.SelectedItem is ItemEntry entry && entry!=currentItem)ShowItem(entry);
            else if(RuleList.SelectedItem is ExcludeRow && !excluding)ShowExclude();
        };
        // the theme's vertical scroll bar is drawn over the list's right edge: while it shows, the lines stop short of it
        // (its 12 and a gap of 4)
        RuleList.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((s,e)=>{
            if(e.OriginalSource is ScrollViewer sv)sv.Padding=new Thickness(0,0,sv.ComputedVerticalScrollBarVisibility==Visibility.Visible?16:0,0);}));
        RuleList.ContextMenu=Menu();
        // the rule menu is for rules: not on a folder line, where the rule being edited may be folded away, nor on the
        // excluded folders' line
        RuleList.ContextMenuOpening+=(s,e)=>{if(LineAt(e.OriginalSource)!=null || EntryAt(e.OriginalSource) is ExcludeRow)e.Handled=true;};
        var moreMenu=Menu();
        More.Click+=delegate{moreMenu.PlacementTarget=More;moreMenu.Placement=PlacementMode.Bottom;moreMenu.IsOpen=true;};
        PreviewKeyDown+=(s,e)=>{
            Key key=e.Key==Key.System?e.SystemKey:e.Key;
            // on a folder line: ← folds, → unfolds, Enter and Space do either; the keys for rules do nothing there. They work
            // on the row of the rule or item being edited, with the keyboard focus in it: not on the list itself, where the
            // focus goes when its row scrolls out of the rows the list makes, while that rule may be out of sight or folded
            var line=RuleList.IsKeyboardFocusWithin?LineAt(Keyboard.FocusedElement):null;
            var entry=RuleList.IsKeyboardFocusWithin?EntryAt(Keyboard.FocusedElement):null;
            bool onRule=line==null && entry!=null && entry==Selected;
            if(line!=null && Keyboard.Modifiers==ModifierKeys.None && (key==Key.Left || key==Key.Right || key==Key.Enter || key==Key.Space)){
                Fold(line,key==Key.Left || key!=Key.Right && !line.Folded);e.Handled=true;
            }
            else if(Keyboard.Modifiers==ModifierKeys.Control && key==Key.D){Duplicate();e.Handled=true;}
            // Ctrl+Z brings back what was deleted last, outside a box of text (in one, it undoes the typing)
            else if(Keyboard.Modifiers==ModifierKeys.Control && key==Key.Z && deleted!=null && !(Keyboard.FocusedElement is TextBoxBase)){UndoDelete();e.Handled=true;}
            else if(onRule && Keyboard.Modifiers==ModifierKeys.Alt && (key==Key.Up || key==Key.Down)){MoveRule(key==Key.Up?-1:1);e.Handled=true;}
            else if(onRule && Keyboard.Modifiers==ModifierKeys.None && key==Key.Delete){DeleteSelected();e.Handled=true;}
            else if(onRule && Keyboard.Modifiers==ModifierKeys.None && key==Key.Enter && IsNarrow && Selected!=null){editing=true;Layout();e.Handled=true;}
        };
        // a click on a folder line folds or unfolds it
        RuleList.PreviewMouseLeftButtonDown+=(s,e)=>{pressedLine=LineAt(e.OriginalSource);};
        RuleList.PreviewMouseLeftButtonUp+=(s,e)=>{
            var line=LineAt(e.OriginalSource);
            if(line!=null && line==pressedLine)Fold(line,!line.Folded);
            pressedLine=null;
        };
        // narrow window: a click on a rule or an item opens its editor
        RuleList.PreviewMouseLeftButtonUp+=(s,e)=>{
            if(!IsNarrow || dragged || Inside<CheckBox>(e.OriginalSource) || EntryAt(e.OriginalSource)==null)return;
            editing=true;Layout();
        };
        // drag a rule to a new place: a line shows where it goes
        RuleList.PreviewMouseLeftButtonDown+=(s,e)=>{dragged=false;dragItem=Inside<CheckBox>(e.OriginalSource)?null:RuleRowAt(e.OriginalSource);dragStart=e.GetPosition(RuleList);};
        RuleList.PreviewMouseMove+=(s,e)=>{
            if(dragItem==null || e.LeftButton!=MouseButtonState.Pressed)return;
            Point p=e.GetPosition(RuleList);
            if(Math.Abs(p.Y-dragStart.Y)<SystemParameters.MinimumVerticalDragDistance && Math.Abs(p.X-dragStart.X)<SystemParameters.MinimumHorizontalDragDistance)return;
            var item=dragItem;dragItem=null;dragged=true;
            DragDrop.DoDragDrop(RuleList,item,DragDropEffects.Move);
            DropLine.Visibility=Visibility.Collapsed;
        };
        // a rule moves only among the rules of the folder of the line dragged (its folders decide where it is): the line
        // stays there
        RuleList.DragOver+=(s,e)=>{
            e.Handled=true;
            var row=e.Data.GetData(typeof(RuleItem))??e.Data.GetData(typeof(RuleCopy));
            if(row==null){e.Effects=DragDropEffects.None;return;}
            e.Effects=DragDropEffects.Move;
            string f=FolderOf(row);var group=Group(f);
            Point at=GapPoint(group,f,GapAt(group,f,e.GetPosition(RuleList)));
            Canvas.SetLeft(DropLine,at.X);Canvas.SetTop(DropLine,at.Y-1);DropLine.Width=Math.Max(0,RuleList.ActualWidth-at.X);DropLine.Visibility=Visibility.Visible;
        };
        RuleList.DragLeave+=delegate{DropLine.Visibility=Visibility.Collapsed;};
        RuleList.Drop+=(s,e)=>{
            DropLine.Visibility=Visibility.Collapsed;
            var row=e.Data.GetData(typeof(RuleItem))??e.Data.GetData(typeof(RuleCopy));
            if(row==null)return;
            var item=RuleOf(row);string f=FolderOf(row);var group=Group(f);
            int from=group.IndexOf(item),gap=GapAt(group,f,e.GetPosition(RuleList)),to=gap>from?gap-1:gap;
            if(from<0 || to==from)return;
            // before the rule of that folder it now comes before, or after the folder's last
            var rest=group.Where(r=>r!=item).ToList();
            rules.Remove(item);rules.Insert(to<rest.Count?rules.IndexOf(rest[to]):rules.IndexOf(rest[rest.Count-1])+1,item);
            Rebuild();RuleList.SelectedItem=row;ScheduleSave();
        };
    }
    // The list as a folder tree: each folder line, the items painted directly in that folder (by name), its rules, then
    // the folders inside it, each named from the folder it sits in ("2026\" under D:\회계); then the rules for every
    // folder, under "All folders" when there are folder lines, and last the excluded folders' line. Read from the top, that
    // is the order File Explorer paints in. A rule for several folders has a line under each. The rules take the tree's
    // order, the order they are saved in: File Explorer takes the rules of an inner folder first, so only the order
    // within one folder counts, and that is the list's (a rule for several folders comes after the rules before it in
    // each of them). A folded line hides what is under it; the rules keep their place in the order.
    void Rebuild(){
        var folders=new List<string>();
        var spelled=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase); // each folder as the list spells it
        void Note(string f){if(f.Length>0 && spelled.TryAdd(f,f))folders.Add(f);}
        foreach(var r in rules)foreach(var s in r.Saved.Sites())Note(s.Folder);
        foreach(var e in items)Note(e.Folder);
        folders.Sort(StringComparer.OrdinalIgnoreCase);
        // a folder that is not a full path (only a hand-edited file has one) stands on its own, as written; a full path
        // is in the longest folder of the list it is within, looked up among the folders around it
        string Around(string f){
            if(!RulesFile.ValidFolder(f))return null;
            for(int i=f.Length-1;i>=0;i--){
                if(f[i]!='\\')continue;
                if(i+1<f.Length && spelled.TryGetValue(f.Substring(0,i+1),out string g) && RulesFile.ValidFolder(g))return g; // "D:\" holds "D:\회계"
                if(spelled.TryGetValue(f.Substring(0,i),out g) && RulesFile.ValidFolder(g))return g; // "D:\회계" holds "D:\회계\2026"
            }
            return null;
        }
        // worked out once: the folder each folder is in, the folders in each (in the list's order), each folder's items and rules
        var around=new Dictionary<string,string>();var inner=new Dictionary<string,List<string>>();
        foreach(var f in folders){
            string p=around[f]=Around(f);
            if(p!=null){if(!inner.TryGetValue(p,out var list))inner[p]=list=new List<string>();list.Add(f);}
        }
        var itemsIn=items.GroupBy(e=>e.Folder,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.ToList(),StringComparer.OrdinalIgnoreCase);
        // each folder's rules ("": the rules for every folder) in the list's order, a rule for several folders in each of
        // theirs; and the rule just before each rule in each of its folders
        var rulesIn=new Dictionary<string,List<RuleItem>>(StringComparer.OrdinalIgnoreCase);var before=new Dictionary<RuleItem,List<RuleItem>>();
        foreach(var r in rules){
            before[r]=new List<RuleItem>();
            foreach(string f in r.Saved.Sites().Select(s=>s.Folder).DefaultIfEmpty("").Distinct(StringComparer.OrdinalIgnoreCase)){
                if(!rulesIn.TryGetValue(f,out var list))rulesIn[f]=list=new List<RuleItem>();
                if(list.Count>0)before[r].Add(list[list.Count-1]);
                list.Add(r);
            }
        }
        var order=new List<RuleItem>();var settled=new HashSet<RuleItem>();var shown=new List<object>();
        // a rule takes its place in the order after the rules before it in each of its folders, which keeps the order
        // within every folder as it is (with one folder each, the tree's order)
        void Settle(RuleItem r){if(!settled.Add(r))return;foreach(var b in before[r])Settle(b);order.Add(r);}
        // a folder's line and what is under it; gives the items and rules under it, in the folders inside too
        List<object> Add(string f,int depth,bool hidden){
            bool closed=folded.Contains(f);FolderRow line=null;
            if(!hidden){string p=around[f];line=new FolderRow(f,p==null?f:f.Substring(p.EndsWith("\\")?p.Length:p.Length+1)+"\\",depth,shown.Count==0?0:depth==0?12:4);shown.Add(line);}
            var inside=new List<object>();
            if(itemsIn.TryGetValue(f,out var here))
                foreach(var e in here.OrderBy(e=>e.DisplayName,StringComparer.CurrentCultureIgnoreCase)){e.Depth=depth+1;inside.Add(e);if(!hidden && !closed)shown.Add(e);}
            if(rulesIn.TryGetValue(f,out var own))
                foreach(var r in own){
                    Settle(r);
                    // the rule's own line under its first folder, a copy of it under the others
                    object row=SamePath(r.Saved.Folder,f)?r:r.CopyAt(f);
                    if(row is RuleCopy c)c.Depth=depth+1;else r.Depth=depth+1;
                    inside.Add(row);if(!hidden && !closed)shown.Add(row);
                }
            if(inner.TryGetValue(f,out var sub))foreach(var g in sub)inside.AddRange(Add(g,depth+1,hidden || closed));
            line?.Fold(closed,inside);
            return inside;
        }
        foreach(var f in folders.Where(f=>around[f]==null))Add(f,0,false);
        var everywhere=rulesIn.TryGetValue("",out var none)?none:new List<RuleItem>();
        // "All folders" also without a rule for every folder, while there are rules: the excluded folders are under it
        bool all=folders.Count>0 && rules.Count>0,allClosed=all && folded.Contains("");
        if(all){var line=new FolderRow("",T.AllFolders,0,12);line.Fold(allClosed,everywhere.Cast<object>().Append(excludeRow).ToList());shown.Add(line);}
        foreach(var r in everywhere){r.Depth=0;Settle(r);if(!allClosed)shown.Add(r);}
        // the excluded folders: the last line under "All folders" (the list's last without folder lines), while there are
        // rules (without a rule for every folder too: the folders can be seen and put in before one is made)
        if(rules.Count>0 && !allClosed)shown.Add(excludeRow);
        // a line that is gone is not folded when it comes back
        folded.RemoveWhere(k=>k.Length==0?!all:!spelled.ContainsKey(k));
        for(int i=0;i<order.Count;i++)if(rules[i]!=order[i])rules.Move(rules.IndexOf(order[i]),i);
        // move the rows already shown rather than show them anew: the selection and the focus stay on their row
        for(int i=0;i<shown.Count;i++){
            int at=-1;
            for(int j=i;j<rows.Count && at<0;j++)if(rows[j]==shown[i] || rows[j] is FolderRow a && shown[i] is FolderRow b && a.Same(b))at=j;
            if(at>=0 && rows[at] is FolderRow kept && kept!=shown[i]){var now=(FolderRow)shown[i];kept.Fold(now.Folded,now.Inside);}
            if(at==i)continue;
            if(at>i)rows.Move(at,i);else rows.Insert(i,shown[i]);
        }
        while(rows.Count>shown.Count)rows.RemoveAt(rows.Count-1);
        if(Selected!=null && rows.Contains(Selected) && RuleList.SelectedItem!=Selected)RuleList.SelectedItem=Selected;
        MarkHeld();
    }
    void Fold(FolderRow line,bool fold){
        if(fold==line.Folded)return;
        if(fold)folded.Add(line.Key);else folded.Remove(line.Key);
        Rebuild();
    }
    // a rule or item added to a folded folder f, or moved into one, unfolds it and the folders around it
    void Reveal(string f){
        folded.RemoveWhere(k=>f.Length==0?k.Length==0:k.Length>0 && (SamePath(k,f) || RulesFile.ValidFolder(f) && RulesFile.ValidFolder(k) && Within(f,k)));
    }
    // the folded line that holds the rule or item being edited shows the selection
    void MarkHeld(){foreach(var line in rows.OfType<FolderRow>())line.Hold(Selected);}
    FolderRow pressedLine;
    static FolderRow LineAt(object source){
        for(var d=source as DependencyObject;d!=null;d=d is Visual?VisualTreeHelper.GetParent(d):LogicalTreeHelper.GetParent(d))if(d is ListBoxItem item)return item.DataContext as FolderRow;
        return null;
    }
    static bool SamePath(string a,string b){return string.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    // folder f is inside folder g: "D:\" holds "D:\회계", "D:\회계" holds "D:\회계\2026" but not "D:\회계2"
    static bool Within(string f,string g){return f.Length>g.Length && f.StartsWith(g,StringComparison.OrdinalIgnoreCase) && (g.EndsWith("\\") || f[g.Length]=='\\');}
    // the rules for folder f ("": every folder), in the list's order
    List<RuleItem> Group(string f){return rules.Where(r=>f.Length==0?r.Saved.Folder.Length==0:r.Saved.Sites().Any(s=>SamePath(s.Folder,f))).ToList();}
    // a rule's row in folder f's group: the rule itself for its first folder, else its copy there
    object RowIn(RuleItem r,string f){return f.Length==0 || SamePath(r.Saved.Folder,f)?r:r.CopyAt(f);}
    static RuleItem RuleOf(object row){return row as RuleItem??((RuleCopy)row).Rule;}
    static string FolderOf(object row){return row is RuleCopy c?c.Folder:((RuleItem)row).Saved.Folder;}
    // a rule added or moved shows its rows: each of its folders unfolds
    void RevealRule(RuleItem r){
        if(r.Saved.Folder.Length==0)Reveal("");
        foreach(var s in r.Saved.Sites())Reveal(s.Folder);
    }
    Point dragStart; object dragItem; bool dragged;
    static bool Inside<TParent>(object source) where TParent:DependencyObject{
        for(var d=source as DependencyObject;d!=null;d=d is Visual?VisualTreeHelper.GetParent(d):LogicalTreeHelper.GetParent(d))if(d is TParent)return true;
        return false;
    }
    static object RuleRowAt(object source){var row=EntryAt(source);return row is RuleItem || row is RuleCopy?row:null;}
    // the rule or item of the row a point is on
    static object EntryAt(object source){
        for(var d=source as DependencyObject;d!=null;d=d is Visual?VisualTreeHelper.GetParent(d):LogicalTreeHelper.GetParent(d))if(d is ListBoxItem item)return item.DataContext is FolderRow?null:item.DataContext;
        return null;
    }
    ListBoxItem Container(object item){return RuleList.ItemContainerGenerator.ContainerFromItem(item) as ListBoxItem;}
    // A list line's summary shows its tooltip only while it is cut short: while the whole text is wider than the room the
    // line has for it, measured as this screen draws it.
    void SummaryTip(object sender,ToolTipEventArgs e){
        var panel=(Panel)sender;var text=panel.Children.OfType<TextBlock>().Last();
        double room=((FrameworkElement)panel.Parent).ActualWidth;
        var rule=panel.DataContext is RuleCopy c?c.Rule.Saved:(panel.DataContext as RuleItem)?.Saved;
        if(WholeWidth(text)<=room && (rule==null || rule.Excluded.Length==0))e.Handled=true;
    }
    // the other folders beside a rule's name: their tooltip (the whole) only while some of it is cut short
    void FolderTip(object sender,ToolTipEventArgs e){if(((Panel)sender).Children.OfType<TextBlock>().All(t=>WholeWidth(t)<=t.ActualWidth+0.5))e.Handled=true;}
    static double WholeWidth(TextBlock text){
        return new FormattedText(text.Text,text.Language.GetEquivalentCulture(),text.FlowDirection,new Typeface(text.FontFamily,text.FontStyle,text.FontWeight,text.FontStretch),
                                 text.FontSize,Brushes.Black,null,TextOptions.GetTextFormattingMode(text),VisualTreeHelper.GetDpi(text).PixelsPerDip).WidthIncludingTrailingWhitespace;
    }
    // the gap before rule i of folder f's rules (group.Count: after the last) that a point is nearest
    int GapAt(List<RuleItem> group,string f,Point p){
        for(int i=0;i<group.Count;i++){
            var c=Container(RowIn(group[i],f));if(c==null)continue;
            double top=c.TranslatePoint(new Point(0,0),RuleList).Y;
            if(p.Y<top+c.ActualHeight/2)return i;
        }
        return group.Count;
    }
    // where that gap's line starts: the left of the folder's rows
    Point GapPoint(List<RuleItem> group,string f,int gap){
        var c=Container(RowIn(group[gap<group.Count?gap:group.Count-1],f));
        if(c==null)return new Point();
        Point at=c.TranslatePoint(new Point(0,0),RuleList);
        return gap<group.Count?at:new Point(at.X,at.Y+c.ActualHeight);
    }
    // the rule or item being edited, or the folded line that holds it
    void FocusSelected(){
        RuleList.UpdateLayout();
        object at=Selected==null?null:rows.Contains(Selected)?Selected:rows.OfType<FolderRow>().FirstOrDefault(f=>f.Holds);
        if(at!=null){RuleList.ScrollIntoView(at);(RuleList.ItemContainerGenerator.ContainerFromItem(at) as ListBoxItem)?.Focus();}
    }
    ContextMenu Menu(){
        var menu=new ContextMenu();
        MenuItem Entry(string text,string keys,string id,Action act){
            var m=new MenuItem{Header=text,InputGestureText=keys};
            AutomationProperties.SetAutomationId(m,id);m.Click+=delegate{act();};menu.Items.Add(m);return m;
        }
        var dup=Entry(T.Duplicate,"Ctrl+D","Duplicate",Duplicate);
        var up=Entry(T.MoveUp,"Alt+↑","MoveUp",()=>MoveRule(-1));
        var down=Entry(T.MoveDown,"Alt+↓","MoveDown",()=>MoveRule(1));
        var line=new Separator();menu.Items.Add(line);
        var del=Entry(T.Delete,"Delete","Delete",DeleteSelected);
        menu.Opened+=delegate{
            // an item has only "Remove from list"
            bool item=currentItem!=null;
            foreach(Control c in new Control[]{dup,up,down,line})c.Visibility=item?Visibility.Collapsed:Visibility.Visible;
            del.Header=item?T.RemoveFromList:T.Delete;
            int i=current==null?-1:rules.IndexOf(current);
            dup.IsEnabled=i>=0 && rules.Count<RulesFile.MaxRules;del.IsEnabled=i>=0 || item;
            // among the rules of the folder of the line selected
            var group=i<0?null:Group(FolderOf(Selected));int at=i<0?-1:group.IndexOf(current);
            up.IsEnabled=at>0;down.IsEnabled=at>=0 && at<group.Count-1;
            // the keys beside an entry: the theme draws them in its grey for what cannot be used; in the light theme, on
            // one that can, the grey of the app's other secondary text
            bool light=Program.Light(this);
            foreach(var m in new[]{dup,up,down,del}){
                m.ApplyTemplate();
                if(m.Template?.FindName("InputGestureText",m) is not TextBlock keys)continue;
                if(light && m.IsEnabled)keys.SetResourceReference(TextBlock.ForegroundProperty,"TextFillColorSecondaryBrush");
                else keys.ClearValue(TextBlock.ForegroundProperty);
            }
        };
        return menu;
    }
    void Select(object item){RuleList.SelectedItem=item;RuleList.ScrollIntoView(item);}
    // shows a rule or an item: selected when its row is shown, else in the editor (its folded line holds it)
    void ShowEntry(object next,bool focus){
        if(next==null){ShowRule(null);return;}
        if(rows.Contains(next))RuleList.SelectedItem=next;else if(next is RuleItem r)ShowRule(r);else ShowItem((ItemEntry)next);
        if(focus)FocusSelected();
    }
    void AddRule(){
        if(rules.Count>=RulesFile.MaxRules)return;
        var item=Track(new RuleItem(T.NewRule,true,RulesFile.Empty()){Problem=true,Fresh=true});
        rules.Add(item);Reveal(item.Saved.Folder);Rebuild();Select(item);editing=true;ScheduleSave();Refresh();
        // the name condition (on in a new rule) takes what is typed first
        Dispatcher.BeginInvoke(new Action(()=>Keyword.FocusTyping()),DispatcherPriority.Input);
    }
    void Duplicate(){
        if(current==null || rules.Count>=RulesFile.MaxRules)return;
        var copy=Track(new RuleItem(T.CopyName(current.Name),current.Enabled,current.Saved.Copy()){Draft=current.Draft?.Copy(),Problem=current.Problem,Fresh=current.Fresh,WarnText=current.WarnText});
        string f=FolderOf(Selected);
        rules.Insert(rules.IndexOf(current)+1,copy);RevealRule(copy);Rebuild();Select(RowIn(copy,f));ScheduleSave();Refresh();
    }
    // up or down among the rules of the folder of the line selected: before or after the next one there
    void MoveRule(int delta){
        if(current==null)return;
        var row=Selected;var group=Group(FolderOf(row));
        int j=group.IndexOf(current)+delta;
        if(j<0 || j>=group.Count)return;
        bool focus=RuleList.IsKeyboardFocusWithin;
        var item=current;
        rules.Remove(item);rules.Insert(rules.IndexOf(group[j])+(delta>0?1:0),item);Rebuild();RuleList.SelectedItem=row;ScheduleSave();
        if(focus)FocusSelected();
    }
    void DeleteRule(){
        if(current==null)return;
        bool focus=RuleList.IsKeyboardFocusWithin;
        int i=rules.IndexOf(current);var gone=current;
        current=null;rules.RemoveAt(i);Rebuild();ScheduleSave();
        deleted=gone;deletedAt=i;
        UndoText.Text=KeepWords(T.Deleted(gone.DisplayName));UndoBar.Visibility=Visibility.Visible;
        editing=false;
        // the next rule may be in a folded folder: the editor shows it, and its folder line the selection. With no rule
        // left, an item
        ShowEntry(rules.Count>0?rules[Math.Min(i,rules.Count-1)]:rows.OfType<ItemEntry>().FirstOrDefault()??(object)items.FirstOrDefault(),focus);
        Refresh();
    }
    void DeleteSelected(){if(currentItem!=null)DeleteItem();else DeleteRule();}
    // an item off the list: the rules paint it again. The next row is shown, as the list goes on from there
    void DeleteItem(){
        if(currentItem==null)return;
        bool focus=RuleList.IsKeyboardFocusWithin;
        int at=rows.IndexOf(currentItem),i=items.IndexOf(currentItem);var gone=currentItem;
        currentItem=null;items.RemoveAt(i);Rebuild();ScheduleSave(true);
        deleted=gone;deletedAt=i;
        UndoText.Text=KeepWords(T.ItemDeleted(gone.DisplayName));UndoBar.Visibility=Visibility.Visible;
        editing=false;
        object next=rows.Skip(Math.Max(at,0)).FirstOrDefault(r=>!(r is FolderRow))??rows.Take(Math.Max(at,0)).LastOrDefault(r=>!(r is FolderRow))??
                    (object)rules.FirstOrDefault()??items.FirstOrDefault();
        ShowEntry(next,focus);
        Refresh();
    }
    void UndoDelete(){
        if(deleted is RuleItem item){rules.Insert(Math.Min(deletedAt,rules.Count),item);RevealRule(item);Rebuild();Select(item);ScheduleSave();Refresh();}
        else if(deleted is ItemEntry entry){
            // painted directly again since (it is on the list once more): that one stays
            var again=items.FirstOrDefault(e=>SamePath(e.Item.Where,entry.Item.Where));
            if(again==null){items.Insert(Math.Min(deletedAt,items.Count),entry);ScheduleSave(true);}else entry=again;
            Reveal(entry.Folder);Rebuild();Select(entry);Refresh();
        }
        HideUndo();
    }
    void HideUndo(){deleted=null;UndoBar.Visibility=Visibility.Collapsed;}

    // Every change is written 0.3 s after the last one (and when the window closes). A delete can be undone after other
    // changes here too. item: the change is to the items painted directly (or LastColor), not to the rules; exclude: to
    // the excluded folders.
    void ScheduleSave(bool item=false,bool exclude=false){
        if(exclude)excludeDirty=true;else if(item)itemsDirty=true;else rulesDirty=true;
        saveTimer.Stop();saveTimer.Start();
    }
    // An item that has moved is saved at its new path, when rules.ini can hold it (Item.Stored). The file is read again
    // under the lock and this window's changes go into it (Merge), so what the new-rule window or File Explorer's menu
    // wrote meanwhile stays; then this window shows what was written. Not written: the changes stay to be written at the
    // next change or on closing, and the reason is given back (and shown, unless show is false).
    string Flush(bool show=true){
        saveTimer.Stop();
        if(!rulesDirty && !itemsDirty && !excludeDirty)return null;
        RulesFile.Snapshot written;bool reread=false;
        try{
            written=RulesFile.Locked(()=>{
                var next=Merge(RulesFile.ReadAll(T.NewRule));
                // the explorer helper reads as many rules and items as the limits: more, added here and elsewhere at once,
                // are not written
                int maxRules=RulesFile.MaxRules,maxItems=RulesFile.MaxItems;
                if(next.Rules.Count>maxRules)throw new System.IO.IOException(T.RulesOver(maxRules));
                if(next.Items.Count>maxItems)throw new System.IO.IOException(T.ItemsOver(maxItems));
                if(excludeDirty && next.Exclude.Count+next.ExcludeOdd.Count>RulesFile.MaxExcluded)throw new System.IO.IOException(T.ExcludedFull);
                RulesFile.Write(next.Rules,next.Items,next.Last,next.PastRules,next.PastItems,next.ExcludeLines);
                // with rules or items past the limits, those that moved up into room freed here are shown, as File
                // Explorer paints them: the file is read again (not read: what was written is shown, as the changes
                // are in the file and writing them again would take out a second line like one removed)
                if(next.PastRules.Count+next.PastItems.Count==0)return next;
                try{return RulesFile.ReadAll(T.NewRule);}catch(Exception){reread=true;return next;}
            });
        }catch(Exception e){
            saveFailed=true;Restate();
            // the busy message says the change is kept; other reasons as they come
            if(show)MessageWindow.Tell(this,T.SaveFailed,e.Message==T.RulesBusy?T.RulesBusyKept:e.Message);
            return e.Message;
        }
        RulesFile.Announce(false);
        rulesDirty=itemsDirty=excludeDirty=false;oddGone.Clear();
        Take(written);
        NoteRules();
        if(saveFailed){saveFailed=false;Restate();}
        // the file is read every second until it is read, for the rules and items that moved up
        if(reread){
            if(rereadTimer==null){rereadTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};rereadTimer.Tick+=delegate{if(Reload()){rereadTimer.Stop();Refresh();}};}
            rereadTimer.Start();
        }
        return null;
    }
    // the state line of the rule or item shown
    void Restate(){if(current!=null)Validate();else if(currentItem!=null)ValidateItem();}
    static string KeyOf(RulesFile.Entry e){return e.Name+"\n"+e.Enabled+"\n"+e.Rule.Keys();}
    // The same item in another reading of the file: by its file number on its drive, else by its path (not when both have
    // file numbers: then another file is at that path).
    static bool SameId(Item o,Item it){return it.FileId.Length>0 && o.FileId==it.FileId && o.Volume==it.Volume;}
    static bool SamePlace(Item o,Item it){return SamePath(o.Path,it.Path) && !(o.FileId.Length>0 && it.FileId.Length>0);}
    static Item Pull(List<Item> list,Item it){
        int at=list.FindIndex(o=>SameId(o,it));
        if(at<0)at=list.FindIndex(o=>SamePlace(o,it));
        if(at<0)return null;
        var found=list[at];list.RemoveAt(at);return found;
    }
    // What Flush writes, from the file as it is now. Rules: this window's when it changed them, then those added elsewhere
    // since (the new-rule window adds at the end); otherwise the file's. Items: those this window changed, field by field
    // (a field it did not change is the file's, so a colour painted from the menu and a path followed here both stay),
    // those added elsewhere, and not those deleted here. LastColor: this window's when it changed it. Excluded folders:
    // this window's when it changed them, less those taken out elsewhere since and with those put in elsewhere (File
    // Explorer's menu); otherwise the file's lines as they are.
    RulesFile.Snapshot Merge(RulesFile.Snapshot file){
        var next=new RulesFile.Snapshot{Rules=file.Rules,Items=file.Items,Last=file.Last,PastRules=file.PastRules,PastItems=file.PastItems,
                                        Exclude=file.Exclude,ExcludeLines=file.ExcludeLines,ExcludeOdd=file.ExcludeOdd};
        if(excludeDirty){
            bool Has(List<Site> list,Site s){return list.Any(o=>SamePath(o.Folder,s.Folder));}
            // a folder kept: its Subfolders this window's when it changed them, else the file's (changed elsewhere since)
            Site Kept(Site s){
                var b=onDisk.Exclude.FirstOrDefault(o=>SamePath(o.Folder,s.Folder));var f=file.Exclude.FirstOrDefault(o=>SamePath(o.Folder,s.Folder));
                return b.Folder!=null && f.Folder!=null && b.Subfolders==s.Subfolders?s with{Subfolders=f.Subfolders}:s;
            }
            // only lines File Explorer cannot read were removed here: the folders are the file's
            var mine=excluded.SequenceEqual(onDisk.Exclude)?file.Exclude.ToList():excluded.Where(s=>!Has(onDisk.Exclude,s) || Has(file.Exclude,s)).Select(Kept).ToList();
            mine.AddRange(file.Exclude.Where(s=>!Has(onDisk.Exclude,s) && !Has(mine,s)));
            // the lines File Explorer cannot read: the file's, less those removed here; then the lines that are not read
            var keep=OddKept(file.ExcludeOdd,false);
            next.Exclude=mine;next.ExcludeOdd=keep;
            int read=file.Exclude.Count+file.ExcludeOdd.Count;
            next.ExcludeLines=RulesFile.ExcludeLines(mine,keep).Concat(RulesFile.ExcludeShift(file.ExcludeRest,read,mine.Count+keep.Count-read)).ToList();
        }
        if(rulesDirty){
            var before=onDisk.Rules.Select(KeyOf).ToList();
            var added=new List<RulesFile.Entry>();
            foreach(var e in file.Rules){int at=before.IndexOf(KeyOf(e));if(at>=0)before.RemoveAt(at);else added.Add(e);}
            next.Rules=rules.Select(r=>new RulesFile.Entry{Name=r.Name,Enabled=r.Enabled,Rule=r.Saved}).Concat(added).ToList();
        }
        if(itemsDirty){
            var was=onDisk.Items.ToList();var there=file.Items.ToList();
            next.Items=new List<Item>();
            foreach(var mine in items.Select(e=>e.Item)){
                Item b=Pull(was,mine),f=Pull(there,mine);
                // changed here: what the editor sets (a move this window followed is not a change made here)
                bool changed=b!=null && !mine.SamePaint(b);
                if(b==null || f==null && changed){next.Items.Add(mine);continue;} // added here, or changed here and deleted there
                if(f==null)continue;                                                         // deleted elsewhere, not changed here
                // a gradient and its end colours are taken together, from here or from the file: taken apart, a direction
                // set here and end colours taken off elsewhere (the menu) would leave a gradient without its end colour
                bool fill=mine.Gradient!=b.Gradient || mine.End!=b.End || mine.DarkEnd!=b.DarkEnd;
                next.Items.Add(new Item{Path=mine.Stored!=b.Path?mine.Stored:f.Path,Volume=mine.Volume!=b.Volume?mine.Volume:f.Volume,
                    FileId=mine.FileId!=b.FileId?mine.FileId:f.FileId,Color=mine.Color!=b.Color?mine.Color:f.Color,
                    Text=mine.Text!=b.Text?mine.Text:f.Text,Skip=mine.Skip!=b.Skip?mine.Skip:f.Skip,
                    Dark=mine.Dark!=b.Dark?mine.Dark:f.Dark,DarkText=mine.DarkText!=b.DarkText?mine.DarkText:f.DarkText,
                    Gradient=fill?mine.Gradient:f.Gradient,End=fill?mine.End:f.End,DarkEnd=fill?mine.DarkEnd:f.DarkEnd});
            }
            foreach(var f in there)if(Pull(was,f)==null)next.Items.Add(f); // added elsewhere; the rest of the file's were deleted here
            next.Last=lastColor!=onDisk.Last?lastColor:file.Last;
        }
        return next;
    }

    // ---- editor

    static int UnitOf(long bytes){return T.UnitOf(bytes);}
    static Draft DraftOf(Rule s){
        long bytes=s.Size>0?s.Size:10L<<20,bytes2=s.SizeMode==2?s.Size2:100L<<20;
        // one size in its own unit, a range in the one both ends fit (as the rule's summary shows them); a size written by
        // hand that does not fit the number box there (1 GB and a byte is 1048577 KB) in a larger one, rounded up (Current
        // keeps its bytes)
        int unit=s.SizeMode==2?Math.Min(UnitOf(bytes),UnitOf(bytes2)):UnitOf(bytes);
        long top=s.SizeMode==2?Math.Max(bytes,bytes2):bytes;
        while(unit<2 && top>(long)RulesFile.MaxSizeValue<<(10*(unit+1)))unit++;
        // days of the month start as this month's first day and today; the dark theme's colours as the light theme's
        bool byDay=s.From.Length>0 || s.Until.Length>0,dark=s.Dark.Length>0;
        var inv=System.Globalization.CultureInfo.InvariantCulture;
        // "This folder" chosen for the first time starts with its subfolders included. A rule written with "Folders only"
        // and extensions shows the extension condition off, as the editor keeps it for "Folders only"
        return new Draft{InFolder=s.Folder.Length>0,Folders=s.Sites(),Excluded=s.Excluded,
            ByDay=byDay,Day1=s.From.Length>0?s.From:s.Until.Length>0?s.Until:DateTime.Now.ToString("yyyy-MM-01",inv),
            Day2=s.From.Length>0 && s.Until.Length>0?s.Until:DateTime.Now.ToString("yyyy-MM-dd",inv),
            UseDark=dark,DarkHex=dark?s.Dark:s.Color,DarkThemeText=dark?s.DarkText.Length==0:s.Text.Length==0,
            DarkTextHex=(dark?s.DarkText:s.Text) is {Length:>0} t?t:"#FFFFFF",
            // a gradient's end colours start as the start colours (and the dark theme's as one colour, as it is painted)
            UseGradient=s.Gradient>0,GradientDown=s.Gradient==2,EndHex=s.End.Length>0?s.End:s.Color,
            DarkEndHex=dark?(s.DarkEnd.Length>0?s.DarkEnd:s.Dark):s.End.Length>0?s.End:s.Color,
            UseKind=s.Kind>0,Kind=Math.Max(s.Kind,1)-1,UseExt=s.Exts.Length>0 && s.Kind!=2,Exts=s.Exts,ExtTyped="",ExtKept="",
            UseName=s.Word.Length>0 || !s.Exists(),Keyword=s.Word,KeywordTyped="",KeywordKept="",Match=s.Match,WithExt=s.WithExt,MatchCase=s.MatchCase,
            UseDate=s.Days>0 || byDay,Days=(s.Days>0?s.Days:7).ToString(),Days2=(s.DateMode==2?s.Days2:30).ToString(),
            DateMode=!byDay?s.DateMode:s.From.Length>0 && s.Until.Length>0?2:s.From.Length>0?0:1,
            UseSize=s.Size>0,SizeValue=T.InUnit(bytes,unit),SizeValue2=T.InUnit(bytes2,unit),SizeUnit=unit,SizeMode=s.SizeMode,
            Hex=s.Color,ThemeText=s.Text.Length==0,TextHex=s.Text.Length>0?s.Text:"#000000"};
    }
    Draft ReadEditor(){
        return new Draft{InFolder=OneFolder.IsChecked==true,Folders=folderList.Typed(),Excluded=skipList.Typed(),
            UseKind=UseKind.IsChecked==true,Kind=KindBox.SelectedIndex,UseExt=UseExt.IsChecked==true,Exts=string.Join("|",Extensions.Chips),ExtTyped=Extensions.Typed,ExtKept=Extensions.Kept,
            UseName=UseName.IsChecked==true,Keyword=string.Join("|",Keyword.Chips),KeywordTyped=Keyword.Typed,KeywordKept=Keyword.Kept,Match=MatchBox.SelectedIndex,WithExt=WithExt.IsChecked==true,MatchCase=MatchCase.IsChecked==true,
            UseDate=UseDate.IsChecked==true,Days=Days.Text,Days2=Days2.Text,ByDay=ByDay.IsChecked==true,Day1=Day1.Text,Day2=Day2.Text,
            DateMode=DateMode.SelectedIndex,UseSize=UseSize.IsChecked==true,SizeValue=SizeValue.Text,SizeValue2=SizeValue2.Text,
            SizeUnit=SizeUnit.SelectedIndex,SizeMode=SizeMode.SelectedIndex,Hex=Hex.Text,ThemeText=ThemeText.IsChecked==true,TextHex=TextHex.Text,
            UseDark=UseDark.IsChecked==true,DarkHex=DarkHex.Text,DarkThemeText=DarkThemeText.IsChecked==true,DarkTextHex=DarkTextHex.Text,
            UseGradient=UseGradient.IsChecked==true,GradientDown=GradientDown.IsChecked==true,EndHex=EndHex.Text,DarkEndHex=DarkEndHex.Text};
    }
    void ShowRule(RuleItem item){
        current=item;currentItem=null;excluding=false;spot=item;MarkHeld();
        if(item==null)return;
        ShowPanels(false);
        loading=true;
        var d=item.Draft??DraftOf(item.Saved);
        RuleName.Text=item.Name;CrumbName.Text=item.DisplayName;
        AllFolders.IsChecked=!d.InFolder;OneFolder.IsChecked=d.InFolder;folderList.Set(d.Folders);skipList.Set(d.Excluded);
        UseKind.IsChecked=d.UseKind;KindBox.SelectedIndex=d.Kind;
        UseName.IsChecked=d.UseName;MatchBox.SelectedIndex=d.Match;Keyword.Set(d.Keyword.Split('|'));Keyword.Typed=d.KeywordTyped;Keyword.Kept=d.KeywordKept;WithExt.IsChecked=d.WithExt;MatchCase.IsChecked=d.MatchCase;
        UseExt.IsChecked=d.UseExt;Extensions.Set(d.Exts.Split('|'));Extensions.Typed=d.ExtTyped;Extensions.Kept=d.ExtKept;
        UseDate.IsChecked=d.UseDate;Days.Text=d.Days;Days2.Text=d.Days2;ByDay.IsChecked=d.ByDay;ByCount.IsChecked=!d.ByDay;Day1.Text=d.Day1;Day2.Text=d.Day2;
        DateMode.SelectedIndex=d.DateMode;
        UseSize.IsChecked=d.UseSize;SizeValue.Text=d.SizeValue;SizeValue2.Text=d.SizeValue2;SizeUnit.SelectedIndex=d.SizeUnit;SizeMode.SelectedIndex=d.SizeMode;
        Hex.Text=d.Hex;ThemeText.IsChecked=d.ThemeText;TextHex.Text=d.TextHex;
        UseDark.IsChecked=d.UseDark;DarkHex.Text=d.DarkHex;DarkThemeText.IsChecked=d.DarkThemeText;DarkTextHex.Text=d.DarkTextHex;
        UseGradient.IsChecked=d.UseGradient;GradientDown.IsChecked=d.GradientDown;GradientAcross.IsChecked=!d.GradientDown;EndHex.Text=d.EndHex;DarkEndHex.Text=d.DarkEndHex;
        loading=false;
        Validate();
        LoadPicker();
    }
    void HookEditor(){
        RuleName.TextChanged+=delegate{
            if(loading || current==null)return;
            current.Name=RulesFile.NameAsRead(RuleName.Text);CrumbName.Text=current.DisplayName;ScheduleSave();
        };
        foreach(TextBox box in new[]{Days,Days2,Day1,Day2,SizeValue,SizeValue2})box.TextChanged+=delegate{Edited();};
        foreach(ChipField field in new[]{Keyword,Extensions})field.Changed+=delegate{Edited();};
        foreach(ToggleButton box in new ToggleButton[]{OneFolder,UseName,WithExt,MatchCase,UseExt,UseDate,UseSize,ThemeText,UseDark,DarkThemeText,UseGradient}){box.Checked+=delegate{Edited();};box.Unchecked+=delegate{Edited();};}
        GradientAcross.Checked+=delegate{Edited();};GradientDown.Checked+=delegate{Edited();};
        // a number of days or days of the month: the list below says "within" or "from", and so on, and keeps its choice
        void DateKindChanged(){
            var modes=ByDay.IsChecked==true?T.DayModes:T.DateModes;var items=new[]{DateWithin,DateBefore,DateBetween};
            for(int i=0;i<3;i++)items[i].Content=modes[i];
            int at=DateMode.SelectedIndex;bool was=loading;loading=true;DateMode.SelectedIndex=-1;DateMode.SelectedIndex=at;loading=was; // shows the new words
            Edited();
        }
        ByCount.Checked+=delegate{DateKindChanged();};ByDay.Checked+=delegate{DateKindChanged();};
        // a calendar under the button: a day clicked goes into the box and closes it; arrow keys move the day, Enter or
        // Esc closes it
        foreach(var (box,pick) in new[]{(Day1,Day1Pick),(Day2,Day2Pick)}){
            pick.Click+=delegate{
                var inv=System.Globalization.CultureInfo.InvariantCulture;
                var calendar=new Calendar();
                if(RulesFile.ValidDate(box.Text.Trim()))calendar.SelectedDate=calendar.DisplayDate=DateTime.ParseExact(box.Text.Trim(),"yyyy-MM-dd",inv);
                var popup=new Popup{Child=calendar,PlacementTarget=pick,Placement=PlacementMode.Bottom,StaysOpen=false};
                calendar.SelectedDatesChanged+=delegate{
                    if(calendar.SelectedDate is DateTime day)box.Text=day.ToString("yyyy-MM-dd",inv);
                    if(Mouse.LeftButton==MouseButtonState.Pressed){Mouse.Capture(null);popup.IsOpen=false;}
                };
                calendar.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Enter || e.Key==Key.Escape){popup.IsOpen=false;e.Handled=true;}};
                popup.Opened+=delegate{Keyboard.Focus(calendar);};
                popup.Closed+=delegate{box.Focus();};
                popup.IsOpen=true;
            };
        }
        // a folder picked with "Add folder" chooses "These folders"
        folderList.Changed+=delegate{Edited();};folderList.Picked+=delegate{OneFolder.IsChecked=true;};
        skipList.Changed+=delegate{Edited();};
        excludeList.Changed+=delegate{ExcludeEdited();};
        // folders have no extension: "Folders only" turns the extension condition off (and the row is dimmed)
        void KindChanged(){if(!loading && FoldersChosen())UseExt.IsChecked=false;Edited();}
        UseKind.Checked+=delegate{KindChanged();};UseKind.Unchecked+=delegate{KindChanged();};
        KindBox.SelectionChanged+=delegate{KindChanged();};
        MatchBox.SelectionChanged+=delegate{Edited();};
        // the name line and the extensions take the column's width, up to 396 (as wide as the conditions in a normal window)
        NameColumn.SizeChanged+=delegate{NameLine.Width=Extensions.Width=Math.Min(396,NameColumn.ActualWidth);};
        foreach(ComboBox box in new[]{DateMode,SizeUnit,SizeMode})box.SelectionChanged+=delegate{Edited();};
        foreach(TextBox box in new[]{Hex,TextHex,DarkHex,DarkTextHex,EndHex,DarkEndHex})box.TextChanged+=delegate{Edited();if(!settingFromPicker && EditedBox()==box)LoadPicker();};
        ContrastFix.Click+=delegate{FixContrast();};
    }
    // A valid editor is saved at once; one that is not keeps the last valid rule in the file.
    void Edited(){
        if(loading)return;
        if(currentItem!=null){ItemEdited();return;}
        if(current==null)return;
        current.Draft=ReadEditor();
        if(!Validate())return;
        Rule next=Current();
        if(next.Keys()==current.Saved.Keys())return;
        // new folders move the rule's lines to those folders' places in the list (unfolded)
        string Places(Rule r){return string.Join("\n",r.Sites().Select(s=>s.Folder)).ToUpperInvariant();}
        bool moved=Places(next)!=Places(current.Saved);
        current.Saved=next;ScheduleSave();
        if(moved){RevealRule(current);Rebuild();Refresh();RuleList.ScrollIntoView(Selected);}
    }
    string TextColorValue(){return ThemeText.IsChecked==true?"":TextHex.Text.ToUpperInvariant();}
    string DarkValue(){return UseDark.IsChecked==true?DarkHex.Text.ToUpperInvariant():"";}
    string DarkTextValue(){return UseDark.IsChecked==true && DarkThemeText.IsChecked!=true?DarkTextHex.Text.ToUpperInvariant():"";}
    // Gradient as Rule and Item hold it; with it off the end colours saved before (kept) stay
    int GradientValue(){return UseGradient.IsChecked!=true?0:GradientDown.IsChecked==true?2:1;}
    string EndValue(string kept){return GradientValue()>0?EndHex.Text.ToUpperInvariant():kept;}
    string DarkEndValue(string kept){return GradientValue()>0 && UseDark.IsChecked==true?DarkEndHex.Text.ToUpperInvariant():kept;}
    // the days of the month the editor shows, by the list's choice (from, until, between): false when they are not valid
    // (a range needs both, the first not later than the second)
    bool DayCondition(out string from,out string until){
        string a=Day1.Text.Trim(),b=Day2.Text.Trim();int mode=DateMode.SelectedIndex;
        from=mode==1?"":a;until=mode==0?"":mode==1?a:b;
        return RulesFile.ValidDate(a) && (mode!=2 || RulesFile.ValidDate(b) && string.CompareOrdinal(a,b)<=0);
    }
    static bool DaysValue(TextBox box,out int d){long v=RulesFile.Whole(box.Text.Trim());d=v>=1 && v<=RulesFile.MaxDays?(int)v:0;return d>0;}
    bool SizeBytes(TextBox box,out long b){long v=RulesFile.Whole(box.Text.Trim());b=v>=1 && v<=RulesFile.MaxSizeValue?v<<(10*(SizeUnit.SelectedIndex+1)):0;return b>0;}
    // the date condition the editor shows: 0 when it is off or not valid (a range needs both ends, the first smaller)
    int DateCondition(out int d2){
        int d;d2=0;
        if(!DaysValue(Days,out d))return 0;
        if(DateMode.SelectedIndex!=2)return d;
        return DaysValue(Days2,out d2) && d<d2?d:0;
    }
    long SizeCondition(out long b2){
        long b;b2=0;
        if(!SizeBytes(SizeValue,out b))return 0;
        if(SizeMode.SelectedIndex!=2)return b;
        return SizeBytes(SizeValue2,out b2) && b<=b2?b:0;
    }
    bool FoldersChosen(){return UseKind.IsChecked==true && KindBox.SelectedIndex==1;}
    // the rule the editor shows, with only the conditions that are on and valid
    Rule Current(){
        var r=new Rule{Word=UseName.IsChecked==true?string.Join("|",Keyword.Names()):"",Color=Hex.Text.ToUpperInvariant(),Text=TextColorValue(),Dark=DarkValue(),DarkText=DarkTextValue(),
                     Gradient=GradientValue(),End=EndValue(current.Saved.End),DarkEnd=DarkEndValue(current.Saved.DarkEnd)};
        if(r.Word.Length>0){r.Match=MatchBox.SelectedIndex;r.WithExt=WithExt.IsChecked==true;r.MatchCase=MatchCase.IsChecked==true;}
        if(UseKind.IsChecked==true)r.Kind=KindBox.SelectedIndex+1;
        if(UseExt.IsChecked==true && !FoldersChosen())r.Exts=string.Join("|",Extensions.Names());
        if(OneFolder.IsChecked==true){var p=folderList.Sites();r.Folder=p[0].Folder;r.Subfolders=p[0].Subfolders;r.More=p.Skip(1).ToArray();}
        r.Excluded=skipList.Sites();
        int d2;long b2;
        if(UseDate.IsChecked==true && ByDay.IsChecked==true){if(DayCondition(out string from,out string until)){r.From=from;r.Until=until;}}
        else if(UseDate.IsChecked==true){r.Days=DateCondition(out d2);r.DateMode=DateMode.SelectedIndex;if(r.DateMode==2)r.Days2=d2;}
        if(UseSize.IsChecked==true){r.Size=SizeCondition(out b2);r.SizeMode=SizeMode.SelectedIndex;if(r.SizeMode==2)r.Size2=b2;}
        // a size written by hand in bytes shows rounded up to its unit (MinSize=1025 as 2 KB): it stays as written while
        // the editor shows the size the rule had
        var had=DraftOf(current.Saved);
        if(r.Size>0 && had.UseSize && r.SizeMode==had.SizeMode && SizeUnit.SelectedIndex==had.SizeUnit && SizeValue.Text.Trim()==had.SizeValue &&
           (r.SizeMode!=2 || SizeValue2.Text.Trim()==had.SizeValue2)){r.Size=current.Saved.Size;r.Size2=current.Saved.Size2;}
        if(r.Days==0)r.DateMode=r.Days2=0;
        if(r.Size==0){r.SizeMode=0;r.Size2=0;}
        return r;
    }
    // Shows what is wrong, if anything, and whether File Explorer shows this rule; true when the editor is valid.
    bool Validate(){
        bool nameOn=UseName.IsChecked==true,dateOn=UseDate.IsChecked==true,sizeOn=UseSize.IsChecked==true;
        bool kindOn=UseKind.IsChecked==true,foldersOnly=FoldersChosen(),extOn=UseExt.IsChecked==true && !foldersOnly;
        // names and extensions: at least one, together within the 255 characters the explorer helper reads, and not
        // wrapped in single quotes as a whole (the file's reader would take them off). The chip fields keep out the
        // characters no file name has.
        string words=string.Join("|",Keyword.Names()),exts=string.Join("|",Extensions.Names());
        bool validWord=words.Length>0 && words.Length<=255 && !(words.StartsWith("'") && words.EndsWith("'"));
        bool validExts=exts.Length>0 && exts.Length<=255 && !(exts.StartsWith("'") && exts.EndsWith("'"));
        int d=0,dEnd;long b,bEnd;
        bool dateRange=DateMode.SelectedIndex==2,sizeRange=SizeMode.SelectedIndex==2,byDay=ByDay.IsChecked==true;
        bool day1=RulesFile.ValidDate(Day1.Text.Trim()),day2=RulesFile.ValidDate(Day2.Text.Trim());
        bool validDays=byDay?day1 && (!dateRange || day2):DaysValue(Days,out d) & (!dateRange || DaysValue(Days2,out dEnd));
        bool validSize=SizeBytes(SizeValue,out b) & (!sizeRange || SizeBytes(SizeValue2,out bEnd));
        // a range must hold something: a number of days the first end smaller than the second; days of the month and sizes
        // the first not larger (one day, one size)
        bool dateOrder=!dateRange || !validDays || (byDay?DayCondition(out _,out _):DateCondition(out dEnd)>0);
        bool sizeOrder=!sizeRange || !validSize || SizeCondition(out bEnd)>0;
        // every folder line a full path, each once (an empty line is not saved, and not told: it shows the example)
        bool folderOn=OneFolder.IsChecked==true;string[] folderErrors=folderList.Errors();
        bool validFolders=folderList.Complete() && folderErrors.All(e=>e.Length==0);
        // the folders the rule skips the same, with "All folders" too
        string[] skipErrors=skipList.Errors();
        bool validSkips=skipList.Complete() && skipErrors.All(e=>e.Length==0);
        bool any=folderOn || kindOn || nameOn || extOn || dateOn || sizeOn;
        bool validRule=any && (!folderOn || validFolders) && validSkips && (!nameOn || validWord) && (!extOn || validExts) && (!dateOn || validDays && dateOrder) && (!sizeOn || validSize && sizeOrder);
        ShowColors();
        string colorError=ColorError();
        bool valid=validRule && colorError.Length==0;
        KindBox.IsEnabled=kindOn;
        MatchBox.IsEnabled=Keyword.IsEnabled=WithExt.IsEnabled=MatchCase.IsEnabled=nameOn;
        UseExt.IsEnabled=!foldersOnly;Extensions.IsEnabled=extOn;
        Days.IsEnabled=Days2.IsEnabled=DateMode.IsEnabled=Day1Box.IsEnabled=Day2Box.IsEnabled=ByCount.IsEnabled=ByDay.IsEnabled=dateOn;
        SizeValue.IsEnabled=SizeValue2.IsEnabled=SizeUnit.IsEnabled=SizeMode.IsEnabled=sizeOn;
        // a range shows the second box: "7 ~ 30 일 전 사이에 수정", "1 ~ 10 MB 사이"
        Visibility showDate=dateRange?Visibility.Visible:Visibility.Collapsed,showSize=sizeRange?Visibility.Visible:Visibility.Collapsed;
        // days of the month: "2026-11-01 부터 수정", without the day word; a range of them has the list first, the two
        // days after it on one line, on a line of their own where the row is not wide enough: "사이에 수정 2026-11-01 ~ 2026-11-30"
        Visibility Shown(bool on){return on?Visibility.Visible:Visibility.Collapsed;}
        DaysTilde.Visibility=showDate;Days2.Visibility=Shown(dateRange && !byDay);Day2Box.Visibility=Shown(dateRange && byDay);
        Days.Visibility=DayWord.Visibility=Shown(!byDay);Day1Box.Visibility=Shown(byDay);
        bool dayRange=byDay && dateRange;
        UIElement pairAfter=dayRange?DateMode:Days;
        if(DateRow.Children.IndexOf(DayPair)!=DateRow.Children.IndexOf(pairAfter)+1){
            DateRow.Children.Remove(DayPair);DateRow.Children.Insert(DateRow.Children.IndexOf(pairAfter)+1,DayPair);
        }
        DateMode.Margin=dayRange?new Thickness(0,0,8,0):new Thickness(byDay?8:0,0,0,0);
        DayWord.Text=T.DayWord(dateRange);
        SizeTilde.Visibility=showSize;SizeValue2.Visibility=showSize;
        // red: a box with no valid number in it (as a day box with no valid day), or both ends of a range in the wrong order
        Mark(Days,dateOn && (!dateOrder || !byDay && !DaysValue(Days,out _)));Mark(Days2,dateOn && (!dateOrder || !byDay && dateRange && !DaysValue(Days2,out _)));
        Mark(Day1,dateOn && (!dateOrder || !day1));Mark(Day2,dateOn && (!dateOrder || !day2));
        Mark(SizeValue,sizeOn && (!sizeOrder || !SizeBytes(SizeValue,out _)));Mark(SizeValue2,sizeOn && (!sizeOrder || sizeRange && !SizeBytes(SizeValue2,out _)));
        string hint="",rangeHint="";
        if(dateOn && validDays && dateOrder){
            if(byDay){if(dateRange)rangeHint=T.DayRange(Day1.Text.Trim(),Day2.Text.Trim());else hint=T.DayHint(Day1.Text.Trim(),DateMode.SelectedIndex==1);}
            else if(dateRange){DaysValue(Days2,out dEnd);rangeHint=T.DateRange(d,dEnd);}
            else hint=T.DateHint(d,DateMode.SelectedIndex==1);
        }
        DateHint.Text=hint;
        DateRangeHint.Text=rangeHint;DateRangeHint.Visibility=rangeHint.Length>0?Visibility.Visible:Visibility.Collapsed;
        string error=!any?T.NoCondition:
            dateOn && !validDays?(byDay?T.BadDay:T.BadDays):dateOn && !dateOrder?(byDay?T.DayOrder:T.DaysOrder):sizeOn && !validSize?T.BadSize:sizeOn && !sizeOrder?T.SizeOrder:"";
        // a path that is not a full path, or a folder listed twice, is shown under its line, in the card above the conditions
        bool folderBad=folderOn && folderErrors.Any(e=>e.Length>0),skipBad=skipErrors.Any(e=>e.Length>0);
        // Names and extensions are told under their fields: a typed name that cannot be one (the rule stays as it is),
        // or none left. A rule that never was valid (a new one) is not told that its field is empty: it shows the hint.
        bool savedValid=Valid(current.Saved);
        string nameError=!nameOn?"":Keyword.BadTyping?T.NameChars:words.Length==0?(savedValid?T.NoName:""):!validWord?T.BadName:"";
        string extError=!extOn?"":Extensions.BadTyping?T.ExtChars:exts.Length==0?(savedValid?T.NoExt:""):!validExts?T.BadExt:"";
        Keyword.Bad=nameError.Length>0;Extensions.Bad=extError.Length>0;
        // a rule that was valid before keeps its last valid conditions in File Explorer (said once, with the first message
        // about what keeps the rule from being saved)
        string keeps=savedValid?T.KeepsPrevious(T.Summary(current.Saved,false)):"";
        folderList.Show(folderOn,folderErrors,keeps);
        WhereLines.Visibility=folderOn?Visibility.Visible:Visibility.Collapsed; // "All folders": no folder lines, no "Add folder"
        if(folderBad)keeps="";
        skipList.Show(true,skipErrors,keeps);
        if(skipBad)keeps="";
        RuleExcludeHead.Visibility=skipList.Count>0?Visibility.Visible:Visibility.Collapsed;
        if(nameError.Length>0 && !validWord)nameError+=keeps;
        else if(extError.Length>0 && !validExts)extError+=keeps;
        else if(error.Length>0)error+=keeps;
        ShowColorStatus(colorError,savedValid);
        Note(NameNote,nameError,nameOn?T.NameHint:"");
        Note(ExtNote,extError,extOn && exts.Length>0?T.ExtHint:"");
        // an empty line takes no room but stays visible, so UI Automation still finds it
        Status.Text=KeepWords(error);AutomationProperties.SetName(Status,error);
        Status.MaxHeight=error.Length>0?double.PositiveInfinity:0;Status.Margin=new Thickness(0,error.Length>0?8:0,0,0);
        // a rule that never was valid, with nothing typed wrong (only conditions still to fill in), waits for them
        bool fresh=!valid && !savedValid && error.Length==0 && nameError.Length==0 && extError.Length==0 && !folderBad && !skipBad && colorError.Length==0;
        bool otherBad=error.Length>0 || nameError.Length>0 || extError.Length>0 || folderBad || skipBad;
        current.Problem=!valid;current.Fresh=fresh;current.WarnText=fresh?T.Waiting:colorError.Length>0 && !otherBad?T.FixColor:T.Fix;
        bool applied=valid && !saveFailed,waiting=fresh && !saveFailed;
        State.Text=saveFailed?T.NotSaved:valid?T.Applied:waiting?T.NotYet:T.NotApplied;
        StateGood.Visibility=applied?Visibility.Visible:Visibility.Collapsed;StateWait.Visibility=waiting?Visibility.Visible:Visibility.Collapsed;
        StateBad.Visibility=applied || waiting?Visibility.Collapsed:Visibility.Visible;
        return valid;
    }
    // the line under a chip field: its error in red, else its hint; an empty line takes no room (and UI Automation still
    // finds it)
    static void Note(TextBlock note,string error,string hint){
        string text=error.Length>0?error:hint;
        note.Text=KeepWords(text);AutomationProperties.SetName(note,text);
        if(error.Length>0)note.SetResourceReference(TextBlock.ForegroundProperty,"SystemFillColorCriticalBrush");else note.ClearValue(TextBlock.ForegroundProperty);
        note.MaxHeight=text.Length>0?double.PositiveInfinity:0;note.Margin=new Thickness(0,text.Length>0?8:0,0,0);
    }
    internal static void Mark(TextBox box,bool bad){
        if(bad)box.SetResourceReference(Control.BorderBrushProperty,"SystemFillColorCriticalBrush");else box.ClearValue(Control.BorderBrushProperty);
        // red while focused or pointed at too: the Fluent template draws the border with these brushes then (as Limits)
        foreach(var key in new[]{"TextControlBorderBrushFocused","TextControlBorderBrushPointerOver"}){
            if(bad)box.Resources[key]=box.FindResource("SystemFillColorCriticalBrush");else box.Resources.Remove(key);
        }
    }
    // The colour fields, for a rule or an item: the dark theme's show the light theme's (dimmed) while "Use different
    // colours" is off, and the picker then edits a light theme's field. Then the swatches and the File Explorer preview.
    void ShowColors(){
        bool dark=UseDark.IsChecked==true,gradient=UseGradient.IsChecked==true,down=GradientDown.IsChecked==true;
        if(!dark){
            bool was=loading;loading=true;
            DarkHex.Text=Hex.Text;DarkThemeText.IsChecked=ThemeText.IsChecked;DarkTextHex.Text=ThemeText.IsChecked==true?"#FFFFFF":TextHex.Text;DarkEndHex.Text=EndHex.Text;
            loading=was;
            if(EditDarkBack.IsChecked==true)EditBack.IsChecked=true;else if(EditDarkText.IsChecked==true)EditText.IsChecked=true;else if(EditDarkEnd.IsChecked==true)EditEnd.IsChecked=true;
        }
        // a gradient: "Background" is the start colour, and each theme has an end colour under it
        if(!gradient){if(EditEnd.IsChecked==true)EditBack.IsChecked=true;else if(EditDarkEnd.IsChecked==true)EditDarkBack.IsChecked=true;}
        EditBack.Content=EditDarkBack.Content=gradient?T.StartColor:T.Background;
        EndLine.Visibility=DarkEndLine.Visibility=gradient?Visibility.Visible:Visibility.Collapsed;GradientWay.IsEnabled=gradient;
        Swatch.Background=BrushOf(Hex.Text);TextSwatch.Background=BrushOf(TextHex.Text);EndSwatch.Background=BrushOf(EndHex.Text);
        DarkSwatch.Background=BrushOf(DarkHex.Text);DarkTextSwatch.Background=BrushOf(DarkTextHex.Text);DarkEndSwatch.Background=BrushOf(DarkEndHex.Text);
        TextHex.IsEnabled=ThemeText.IsChecked!=true;DarkTextHex.IsEnabled=DarkThemeText.IsChecked!=true;
        // a code that is not #RRGGBB, in a field that counts (ColorError)
        Mark(Hex,!RulesFile.ValidColor(Hex.Text));Mark(EndHex,gradient && !RulesFile.ValidColor(EndHex.Text));
        Mark(TextHex,ThemeText.IsChecked!=true && !RulesFile.ValidColor(TextHex.Text));
        Mark(DarkHex,dark && !RulesFile.ValidColor(DarkHex.Text));Mark(DarkEndHex,dark && gradient && !RulesFile.ValidColor(DarkEndHex.Text));
        Mark(DarkTextHex,dark && DarkThemeText.IsChecked!=true && !RulesFile.ValidColor(DarkTextHex.Text));
        DarkFields.IsEnabled=dark;DarkSwatch.Opacity=DarkTextSwatch.Opacity=DarkEndSwatch.Opacity=dark?1:0.45;
        Preview(LightRow,LightPickedRow,new[]{LightName,LightPicked},new[]{LightTime,LightPickedTime},Hex.Text,gradient?EndHex.Text:"",down,ThemeText.IsChecked==true?"":TextHex.Text,
                Color.FromRgb(0,0,0),Color.FromRgb(0x6D,0x6D,0x6D));
        Preview(DarkRow,DarkPickedRow,new[]{DarkName,DarkPicked},new[]{DarkTime,DarkPickedTime},DarkHex.Text,gradient?DarkEndHex.Text:"",down,DarkThemeText.IsChecked==true?"":DarkTextHex.Text,
                Color.FromRgb(255,255,255),Color.FromRgb(0xDE,0xDE,0xDE));
        ShowContrast(gradient,dark);
        ShowTarget();
    }
    // the edited colour over the picker (its swatch, theme and name), and its line marked
    void ShowTarget(){
        foreach(var (edit,mark,dark) in new[]{(EditBack,BackMark,false),(EditEnd,EndMark,false),(EditText,TextMark,false),
                                               (EditDarkBack,DarkBackMark,true),(EditDarkEnd,DarkEndMark,true),(EditDarkText,DarkTextMark,true)}){
            mark.Visibility=edit.IsChecked==true?Visibility.Visible:Visibility.Hidden;
            if(edit.IsChecked==true)TargetName.Text=(dark?T.DarkTheme:T.LightTheme)+" · "+edit.Content;
        }
        TargetSwatch.Background=BrushOf(EditedBox().Text);
    }
    // Text a theme's painted rows hardly show: under 3:1 against the row (anywhere along a gradient), with the theme's text
    // colour or its own (one that is not valid is told as an error instead). The button gives the theme black or white
    // text, whichever reads better: the light theme's fields while the dark theme takes them ("Use different colors" off).
    // Neither reading well (a gradient from dark to light), there is no button.
    string fixLight,fixDark;
    void ShowContrast(bool gradient,bool dark){
        string end=gradient?EndHex.Text:"",darkEnd=gradient?DarkEndHex.Text:"";
        string text=ThemeText.IsChecked==true?"":TextHex.Text,darkText=DarkThemeText.IsChecked==true?"":DarkTextHex.Text;
        bool lightLow=(ThemeText.IsChecked==true || RulesFile.ValidColor(text)) && Lowest(Hex.Text,end,TextOn(text,false))<3;
        bool darkLow=(DarkThemeText.IsChecked==true || RulesFile.ValidColor(darkText)) && Lowest(DarkHex.Text,darkEnd,TextOn(darkText,true))<3;
        fixLight=lightLow || darkLow && !dark?Readable(Hex.Text,end):null;
        fixDark=darkLow && dark?Readable(DarkHex.Text,darkEnd):null;
        if(fixLight!=null && Lowest(Hex.Text,end,ParseColor(fixLight))<3)fixLight=null;
        if(fixDark!=null && Lowest(DarkHex.Text,darkEnd,ParseColor(fixDark))<3)fixDark=null;
        if(fixLight==null && fixDark==null)ContrastText.Inlines.Remove(ContrastFix);
        else if(!ContrastText.Inlines.Contains(ContrastFix))ContrastText.Inlines.Add(ContrastFix);
        ContrastWarn.Visibility=lightLow || darkLow?Visibility.Visible:Visibility.Collapsed;
        if(!lightLow && !darkLow)return;
        string why=T.LowContrast(lightLow,darkLow);
        ContrastWhy.Text=KeepWords(why);AutomationProperties.SetName(ContrastText,why);
        string one=fixLight==null || fixDark==null || fixLight==fixDark?fixLight??fixDark:null;
        string label=one==null?T.UseReadable:one=="#000000"?T.UseBlack:T.UseWhite;
        ContrastFixLabel.Text=KeepWords(label);AutomationProperties.SetName(ContrastFix,label);
    }
    void FixContrast(){
        string light=fixLight,dark=fixDark; // each change below shows the colours again
        if(light!=null){TextHex.Text=light;ThemeText.IsChecked=false;}
        if(dark!=null){DarkTextHex.Text=dark;DarkThemeText.IsChecked=false;}
    }
    // a theme's text: its own colour, or File Explorer's ("" text)
    static int TextOn(string text,bool dark){return text.Length>0?ParseColor(text):dark?0xFFFFFF:0x000000;}
    static double Luminance(int c){
        double Linear(int v){double x=v/255.0;return x<=0.04045?x/12.92:Math.Pow((x+0.055)/1.055,2.4);}
        return 0.2126*Linear(c>>16&255)+0.7152*Linear(c>>8&255)+0.0722*Linear(c&255);
    }
    static double Contrast(int a,int b){double x=Luminance(a),y=Luminance(b);return (Math.Max(x,y)+0.05)/(Math.Min(x,y)+0.05);}
    // the least contrast of text on a row, at points along a gradient (21, the most, while the row's colour is not valid)
    static double Lowest(string back,string end,int text){
        if(!RulesFile.ValidColor(back))return 21;
        int a=ParseColor(back),b=RulesFile.ValidColor(end)?ParseColor(end):a;
        double low=21;
        for(int i=0;i<=8;i++){
            int Mix(int shift){return (int)Math.Round(((a>>shift&255)*(8-i)+(b>>shift&255)*i)/8.0);}
            low=Math.Min(low,Contrast(Mix(16)<<16|Mix(8)<<8|Mix(0),text));
        }
        return low;
    }
    static string Readable(string back,string end){return Lowest(back,end,0x000000)>=Lowest(back,end,0xFFFFFF)?"#000000":"#FFFFFF";}
    // a colour that is not valid, under the colour fields: an example, and that File Explorer keeps the last valid colours
    void ShowColorStatus(string error,bool keeps){
        string text=error.Length==0?"":error+T.ColorExample+(keeps?T.KeepsColor:"");
        ColorStatus.Text=KeepWords(text);AutomationProperties.SetName(ColorStatus,text);
        ColorStatus.MaxHeight=text.Length>0?double.PositiveInfinity:0;ColorStatus.Margin=new Thickness(0,text.Length>0?8:0,0,0);
    }
    // what is wrong with the colours, "" when nothing is
    string ColorError(){
        bool gradient=UseGradient.IsChecked==true;
        return !RulesFile.ValidColor(Hex.Text)?T.BadColor:gradient && !RulesFile.ValidColor(EndHex.Text)?T.BadEnd:
               ThemeText.IsChecked!=true && !RulesFile.ValidColor(TextHex.Text)?T.BadText:
               !RulesFile.ValidColor(DarkHex.Text)?T.BadDarkColor:gradient && !RulesFile.ValidColor(DarkEndHex.Text)?T.BadDarkEnd:
               DarkThemeText.IsChecked!=true && !RulesFile.ValidColor(DarkTextHex.Text)?T.BadDarkText:"";
    }
    // one theme's painted rows; end "" for one colour; text "" for the theme's (name and time colours)
    static void Preview(Border row,Border picked,TextBlock[] names,TextBlock[] times,string back,string end,bool down,string text,Color name,Color time){
        row.Background=FillOf(back,end,down);
        // selected, File Explorer shows the paint 10 darker (ColorMath.Shade)
        picked.Background=FillOf(back,end,down,2);
        Brush custom=RulesFile.ValidColor(text)?BrushOf(text):null;
        foreach(var t in names)t.Foreground=custom??new SolidColorBrush(name);
        foreach(var t in times)t.Foreground=custom??new SolidColorBrush(time);
    }

    // ---- items painted directly

    void HookItems(){
        // "Add rule" ▾: a file or folder picked here is painted directly
        var addMenu=new ContextMenu();
        void Pick(string text,string id,Func<string> pick){
            var m=new MenuItem{Header=text};AutomationProperties.SetAutomationId(m,id);
            m.Click+=delegate{string path=pick();if(path!=null)AddItem(path);};
            addMenu.Items.Add(m);
        }
        Pick(T.PickFile,"PickFile",()=>{var d=new Microsoft.Win32.OpenFileDialog{Title=T.PickFile.TrimEnd('…'),DereferenceLinks=false};return d.ShowDialog(this)==true?d.FileName:null;});
        Pick(T.PickItemFolder,"PickItemFolder",()=>{var d=new Microsoft.Win32.OpenFolderDialog{Title=T.PickItemFolder.TrimEnd('…')};return d.ShowDialog(this)==true?d.FolderName:null;});
        AddMore.Click+=delegate{addMenu.PlacementTarget=AddMore;addMenu.Placement=PlacementMode.Bottom;addMenu.IsOpen=true;};
        var itemMenu=Menu();
        ItemMore.Click+=delegate{itemMenu.PlacementTarget=ItemMore;itemMenu.Placement=PlacementMode.Bottom;itemMenu.IsOpen=true;};
        ShowInExplorer.Click+=delegate{if(currentItem!=null)System.Diagnostics.Process.Start("explorer.exe","/select,\""+currentItem.Item.Where+"\"");};
        RemoveMissing.Click+=delegate{DeleteItem();};
        PaintThis.Checked+=delegate{Edited();};DontPaint.Checked+=delegate{Edited();};
    }
    // the colour a new item takes: the one last painted with directly, as File Explorer's menu does
    string NewColor(){return lastColor.Length>0?lastColor:RulesFile.DefaultColor;}
    // A file or folder picked here: painted directly with that colour (text black on a light one), or shown when it is
    // on the list already. A drive's root cannot be one.
    void AddItem(string path){
        var entry=items.FirstOrDefault(e=>SamePath(e.Item.Where,path));
        if(entry==null){
            if(!RulesFile.ValidFolder(path) || path.EndsWith("\\") || items.Count>=RulesFile.MaxItems)return;
            string color=NewColor();
            var it=new Item{Path=path,Now=path,Color=color,Text=RulesFile.Light(color)?"#000000":""};
            RulesFile.Identify(it);
            entry=new ItemEntry(it);items.Add(entry);ScheduleSave(true);LookUp();
        }
        Reveal(entry.Folder);Rebuild();Select(entry);editing=true;Refresh();
    }
    // a rule's cards, or an item's: its name and place, how it is painted, its colour (when painted) and how it is
    // followed. The colour card and its File Explorer sample are the same for both
    void ShowPanels(bool item){
        Visibility r=item?Visibility.Collapsed:Visibility.Visible,i=item?Visibility.Visible:Visibility.Collapsed;
        RuleHead.Visibility=WhereCard.Visibility=ConditionsCard.Visibility=r;
        ItemHead.Visibility=ItemPathLine.Visibility=MethodCard.Visibility=FollowCard.Visibility=i;
        ExcludePanel.Visibility=Visibility.Collapsed;
        if(!item){MissingBar.Visibility=Visibility.Collapsed;ColorCard.Visibility=Visibility.Visible;}
        ColorStatus.Text="";ColorStatus.MaxHeight=0;
        PreviewNote.Visibility=item?Visibility.Collapsed:Visibility.Visible;
        string[] names=item?new[]{T.ItemPreviewNames[0],currentItem.DisplayName,currentItem.DisplayName,T.ItemPreviewNames[1]}:T.PreviewNames;
        LightTop.Text=DarkTop.Text=names[0];LightName.Text=DarkName.Text=names[1];LightPicked.Text=DarkPicked.Text=names[2];LightBottom.Text=DarkBottom.Text=names[3];
    }
    void ShowItem(ItemEntry entry){
        current=null;currentItem=entry;excluding=false;spot=entry;MarkHeld();
        if(entry==null)return;
        ShowPanels(true);
        var it=entry.Item;
        loading=true;
        Hex.Text=it.Color.Length>0?it.Color:NewColor();ThemeText.IsChecked=it.Text.Length==0;TextHex.Text=it.Text.Length>0?it.Text:"#000000";
        UseDark.IsChecked=it.Dark.Length>0;DarkHex.Text=it.Dark.Length>0?it.Dark:Hex.Text;DarkThemeText.IsChecked=it.DarkText.Length==0;DarkTextHex.Text=it.DarkText.Length>0?it.DarkText:"#FFFFFF";
        // the end colours as a rule's (DraftOf)
        UseGradient.IsChecked=it.Gradient>0;GradientDown.IsChecked=it.Gradient==2;GradientAcross.IsChecked=it.Gradient!=2;EndHex.Text=it.End.Length>0?it.End:Hex.Text;
        DarkEndHex.Text=it.Dark.Length>0?(it.DarkEnd.Length>0?it.DarkEnd:DarkHex.Text):EndHex.Text;
        PaintThis.IsChecked=!it.Skip;DontPaint.IsChecked=it.Skip;
        CrumbName.Text=entry.DisplayName;
        loading=false;
        ShowFacts();ValidateItem();LoadPicker();
    }
    // what the look-up found about the item being edited: its name and place, whether it is there, how it is followed
    void ShowFacts(){
        var e=currentItem;if(e==null)return;
        ItemGlyph.Text=e.IsFolder?"":"";ItemName.Text=e.DisplayName;
        ItemPath.Text=(e.Missing?T.LastPlace:"")+e.Folder;ItemPath.ToolTip=e.Item.Where;
        ShowInExplorer.Visibility=e.Missing?Visibility.Collapsed:Visibility.Visible;
        MissingBar.Visibility=e.Missing?Visibility.Visible:Visibility.Collapsed;
        // followed by its file number on its drive; or only at this path, and why
        string drive=RulesFile.RootOf(e.Item.Where);bool followed=e.Item.FileId.Length>0;
        FollowLines.Visibility=followed?Visibility.Visible:Visibility.Collapsed;FollowInfo.Visibility=followed?Visibility.Collapsed:Visibility.Visible;
        FollowLines.Children.Clear();
        if(followed)foreach(string line in T.FollowLines(drive))FollowLines.Children.Add(new TextBlock{Text="•  "+KeepWords(line),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,4)});
        else FollowInfoText.Text=KeepWords(T.NoFollow(drive,e.DriveSystem));
    }
    // Shows how the item is painted, what is wrong with its colour, if anything, and whether File Explorer shows it;
    // true when the editor is valid (a colour that is not valid does not count while the item is not painted).
    bool ValidateItem(){
        var e=currentItem;
        bool skip=DontPaint.IsChecked==true;
        ShowColors();
        string error=skip?"":ColorError();
        bool valid=error.Length==0;
        ShowColorStatus(error,true);
        ColorCard.Visibility=skip?Visibility.Collapsed:Visibility.Visible;
        MethodNote.Text=KeepWords(T.MethodNote(skip,e.Rule));
        bool shown=valid && !e.Missing && !saveFailed;
        ItemState.Text=e.Missing?T.Missing:saveFailed?T.NotSaved:valid?T.Applied:T.NotApplied;
        ItemStateGood.Visibility=shown?Visibility.Visible:Visibility.Collapsed;ItemStateBad.Visibility=shown?Visibility.Collapsed:Visibility.Visible;
        return valid;
    }
    // A valid colour is saved at once (and is the colour last painted with); one that is not keeps the last valid one.
    // An item with no valid colour yet stays not painted.
    void ItemEdited(){
        var e=currentItem;var it=e.Item;
        ValidateItem();
        bool changed=false;
        if(ColorError().Length==0){
            string color=Hex.Text.ToUpperInvariant(),text=TextColorValue(),dark=DarkValue(),darkText=DarkTextValue(),end=EndValue(it.End),darkEnd=DarkEndValue(it.DarkEnd);
            int gradient=GradientValue();
            if(color!=it.Color || text!=it.Text || dark!=it.Dark || darkText!=it.DarkText || gradient!=it.Gradient || end!=it.End || darkEnd!=it.DarkEnd){
                it.Color=color;it.Text=text;it.Dark=dark;it.DarkText=darkText;it.Gradient=gradient;it.End=end;it.DarkEnd=darkEnd;lastColor=color;changed=true;
            }
        }
        bool skip=DontPaint.IsChecked==true || it.Color.Length==0;
        if(skip!=it.Skip){it.Skip=skip;changed=true;}
        if(!changed)return;
        e.Refresh();ScheduleSave(true);
    }

    // ---- excluded folders: [Exclude], where the rules for every folder do not paint

    // in the editor, in place of a rule's or an item's cards
    void ShowExclude(){
        current=null;currentItem=null;excluding=true;spot=excludeRow;MarkHeld();
        foreach(var e in new FrameworkElement[]{RuleHead,WhereCard,ConditionsCard,ColorCard,ItemHead,ItemPathLine,MissingBar,MethodCard,FollowCard})e.Visibility=Visibility.Collapsed;
        ExcludePanel.Visibility=Visibility.Visible;CrumbName.Text=T.ExcludeTitle;
        excludeList.Set(excludeTyped??excluded.ToArray());
        ValidateExclude();
    }
    // what is wrong with each line; true when every line is a full path, each once
    bool ValidateExclude(){
        string[] errors=excludeList.Errors();
        excludeList.Show(true,errors,T.KeepsExcluded);
        return excludeList.Complete() && errors.All(e=>e.Length==0);
    }
    // Valid lines are saved at once; lines that are not keep the excluded folders saved before in the file.
    void ExcludeEdited(){
        if(!excluding)return;
        excludeTyped=excludeList.Typed();
        if(!ValidateExclude())return;
        var next=excludeList.Sites().ToList();
        if(next.SequenceEqual(excluded))return;
        excluded=next;excludeRow.Count=excluded.Count;ScheduleSave(exclude:true);NoteRules();
    }

    // The [Exclude] lines File Explorer cannot read, under the excluded folders: each with its folder and its Subfolders
    // value as written and a button that removes it; none: the card is not shown. They take numbers as the folders do
    // (FolderList.Kept).
    void ShowOdd(){
        excludeList.Kept=odd.Count;
        OddCard.Visibility=odd.Count>0?Visibility.Visible:Visibility.Collapsed;
        OddTitle.Text=T.OddTitle(odd.Count);OddClearBox.Visibility=odd.Count>1?Visibility.Visible:Visibility.Collapsed;
        OddLines.Children.Clear();
        for(int i=0;i<odd.Count;i++){
            var line=odd[i];int n=i+1;
            var path=new TextBlock{Text=line[0],ToolTip=line[0],TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
            var value=new TextBlock{Text=T.OddValue(line[1]),FontSize=12,Margin=new Thickness(12,0,0,0),VerticalAlignment=VerticalAlignment.Center};
            value.SetResourceReference(TextBlock.ForegroundProperty,"TextFillColorSecondaryBrush");
            var remove=new Button{Style=(Style)FindResource("Plain"),Width=32,Height=32,Padding=new Thickness(0),Margin=new Thickness(4,0,0,0),VerticalAlignment=VerticalAlignment.Center,
                                  Content=new TextBlock{Text="",Style=(Style)FindResource("Icon"),FontSize=12}};
            AutomationProperties.SetName(remove,T.RemovePath(line[0]));
            AutomationProperties.SetAutomationId(path,"OddPath"+n);AutomationProperties.SetAutomationId(value,"OddValue"+n);AutomationProperties.SetAutomationId(remove,"OddRemove"+n);
            remove.Click+=delegate{RemoveOdd(line);};
            var row=new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            Grid.SetColumn(value,1);Grid.SetColumn(remove,2);
            row.Children.Add(path);row.Children.Add(value);row.Children.Add(remove);
            var box=new Border{BorderThickness=new Thickness(0,1,0,0),Child=row};
            box.SetResourceReference(Border.BorderBrushProperty,"DividerStrokeColorDefaultBrush");
            OddLines.Children.Add(box);
        }
    }
    // The file's lines of that kind, less those removed here and not written yet. Of lines written alike, a removal here
    // and a line the file has lost since this window read it (onDisk) count as one: as many stay as this window shows,
    // while the file has them. Each removal takes the line at its place among those written alike. forget: the removals
    // the file no longer has room for are dropped (Take, which then compares with this file).
    List<string[]> OddKept(List<string[]> file,bool forget){
        var keep=file.ToList();var applied=new List<(string[] line,int nth)>();
        bool Same(string[] a,string[] b){return a[0]==b[0] && a[1]==b[1];}
        foreach(var gone in oddGone){
            int was=onDisk.ExcludeOdd.Count(o=>Same(o,gone.line)),here=oddGone.Count(g=>Same(g.line,gone.line)),now=file.Count(o=>Same(o,gone.line));
            if(applied.Count(g=>Same(g.line,gone.line))>=Math.Min(here,Math.Max(0,now-(was-here))))continue;
            var places=Enumerable.Range(0,keep.Count).Where(i=>Same(keep[i],gone.line)).ToList();
            keep.RemoveAt(places[Math.Min(gone.nth,places.Count-1)]);applied.Add(gone);
        }
        if(forget)oddGone=applied;
        return keep;
    }
    // One of those lines is removed (null: all of them), and saved as the excluded folders are. The focus goes on to the
    // line that takes its place, or the one above.
    void RemoveOdd(string[] line){
        int at=line==null?0:odd.IndexOf(line);
        int Nth(int i){return odd.Take(i).Count(o=>o[0]==odd[i][0] && o[1]==odd[i][1]);}
        if(line==null){while(odd.Count>0){oddGone.Add((odd[0],0));odd.RemoveAt(0);}}else{oddGone.Add((line,Nth(at)));odd.RemoveAt(at);}
        ShowOdd();
        if(odd.Count>0)((Grid)((Border)OddLines.Children[Math.Min(at,odd.Count-1)]).Child).Children[2].Focus();
        ScheduleSave(exclude:true);
    }

    // What each item is now, read off the window's thread (a network path can take long to answer): where it is (its file
    // number may have taken it elsewhere), whether it is there and a folder, its date and size (for the rules' notes),
    // and its drive's file system when that is why it is not followed. An answer for an older list is dropped.
    sealed class Facts {public bool Missing,IsFolder;public DateTime Modified;public long Size;public string System;}
    int lookTicket;
    void LookUp(){
        var entries=items.ToList();var copies=entries.Select(e=>e.Item.Copy()).ToList();int ticket=++lookTicket;
        System.Threading.Tasks.Task.Run(()=>{
            RulesFile.SetThreadErrorMode(1,out uint old); // an empty card reader fails, without asking for a disk
            try{RulesFile.Resolve(copies);return copies.Select(Look).ToList();}finally{RulesFile.SetThreadErrorMode(old,out _);}
        }).ContinueWith(t=>Dispatcher.BeginInvoke(new Action(()=>{
            if(ticket!=lookTicket || t.IsFaulted)return;
            bool moved=false;
            for(int i=0;i<entries.Count;i++){
                var e=entries[i];var f=t.Result[i];string before=e.Folder;
                e.Item.Now=copies[i].Now;e.Known=true;e.Missing=f.Missing;e.IsFolder=f.IsFolder;e.Modified=f.Modified;e.Size=f.Size;e.DriveSystem=f.System;
                moved|=!SamePath(before,e.Folder);
                e.Refresh();
            }
            if(moved)Rebuild();
            NoteRules();
            if(currentItem!=null){CrumbName.Text=currentItem.DisplayName;ShowPanels(true);ShowFacts();ValidateItem();}
        })));
    }
    static Facts Look(Item c){
        var f=new Facts{System=""};
        string at=c.Now;
        f.IsFolder=at.Length>0 && System.IO.Directory.Exists(at);
        f.Missing=at.Length==0 || !f.IsFolder && !System.IO.File.Exists(at);
        // gone between the two looks: its date and size stay unknown
        if(!f.Missing)try{
            var info=f.IsFolder?(System.IO.FileSystemInfo)new System.IO.DirectoryInfo(at):new System.IO.FileInfo(at);
            f.Modified=info.LastWriteTimeUtc;f.Size=f.IsFolder?-1:((System.IO.FileInfo)info).Length;
        }catch(System.IO.IOException){}catch(UnauthorizedAccessException){}
        string root=RulesFile.RootOf(c.Where);
        if(root.StartsWith("\\\\") || root.Length==2 && new System.IO.DriveInfo(root).DriveType==System.IO.DriveType.Network)f.System=null;
        else{string fs=RulesFile.FileSystem(root);if(fs.StartsWith("FAT",StringComparison.OrdinalIgnoreCase) || fs.Equals("exFAT",StringComparison.OrdinalIgnoreCase))f.System=fs;}
        return f;
    }
    // the rule that would paint each item if it were not chosen directly, for its line and its editor
    // The rules that can paint, in the order they are tried, are picked once for all the items, each with its extensions
    // and names split (with 1000 rules and 5000 items, picking them for each item took about a second, and splitting
    // them for each item about another second).
    void NoteRules(){
        // a rule for several folders once for each (a rule for every folder: once, with no folder)
        var order=rules.Where(r=>r.Enabled && Valid(r.Saved))
                       .SelectMany(r=>r.Saved.Folder.Length==0?new[]{(r,new Site("",true))}:r.Saved.Sites().Select(s=>(r,s)))
                       .OrderByDescending(p=>p.Item2.Folder.TrimEnd('\\').Length)
                       .Select(p=>(p.Item1,p.Item2,p.Item1.Saved.Exts.Split('|'),p.Item1.Saved.Words())).ToList();
        var skip=excluded.Where(s=>RulesFile.ValidFolder(s.Folder)).ToList();
        foreach(var e in items)e.Rule=RuleFor(e,order,skip);
        if(currentItem!=null)ValidateItem();
    }
    // the folder is the site's folder, or inside it when the site counts its subfolders (folders without the last \)
    static bool In(string folder,Site site){
        string own=site.Folder.TrimEnd('\\');
        return folder.StartsWith(own,StringComparison.OrdinalIgnoreCase) && (folder.Length==own.Length || site.Subfolders && folder.Length>own.Length && folder[own.Length]=='\\');
    }
    // As File Explorer's helper picks a rule for a row (its ruleFor): the enabled, valid rules, the one with the longest
    // folder the item is in first (stable; a rule for several folders counts with that one), the first whose every
    // condition meets the item; the rules for every folder not in an excluded folder. Names and extensions: letter case
    // does not count, except in the names of a rule that matches it; names are compared with the name without its
    // extension unless the rule says with; days of 24 hours; size only for files. The name read is the item's file name (File Explorer may show another).
    // null: none, or not known. order: the enabled, valid rules with each of their folders, longest first, and each
    // rule's extensions and names; skip: the excluded folders (NoteRules).
    string RuleFor(ItemEntry e,List<(RuleItem,Site,string[],string[])> order,List<Site> skip){
        if(!e.Known || e.Missing)return null;
        string name=e.DisplayName,stem=name,ext="",folder=e.Folder.TrimEnd('\\');
        bool excludedHere=skip.Any(s=>In(folder,s));
        int dot=name.LastIndexOf('.');
        if(!e.IsFolder && dot>0 && dot+1<name.Length){stem=name.Substring(0,dot);ext=name.Substring(dot+1);}
        DateTime now=DateTime.UtcNow;
        bool Recent(int days){return e.Modified>=now.AddDays(-days);}
        foreach(var (r,site,exts,words) in order){
            var s=r.Saved;
            if(site.Folder.Length==0?excludedHere:!In(folder,site))continue;
            if(s.Kind>0 && (s.Kind==2)!=e.IsFolder)continue;
            if(s.Exts.Length>0 && !exts.Any(x=>string.Equals(x,ext,StringComparison.OrdinalIgnoreCase)))continue;
            string text=s.WithExt?name:stem;
            var letters=s.MatchCase?StringComparison.Ordinal:StringComparison.OrdinalIgnoreCase;
            if(s.Word.Length>0 && !words.Any(w=>s.Match==0?text.Contains(w,letters):s.Match==1?text.StartsWith(w,letters):text.Equals(w,letters)))continue;
            if(s.Days>0){
                bool meets=s.DateMode==0?Recent(s.Days):s.DateMode==1?!Recent(s.Days):Recent(s.Days2) && !Recent(s.Days);
                if(!meets)continue;
            }
            if(s.From.Length>0 || s.Until.Length>0){
                // the local day it was modified on, both ends included
                string day=e.Modified.ToLocalTime().ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
                if(s.From.Length>0 && string.CompareOrdinal(day,s.From)<0 || s.Until.Length>0 && string.CompareOrdinal(day,s.Until)>0)continue;
            }
            if(s.Size>0){
                if(e.IsFolder)continue;
                bool meets=s.SizeMode==0?e.Size>=s.Size:s.SizeMode==1?e.Size<=s.Size:e.Size>=s.Size && e.Size<=s.Size2;
                if(!meets)continue;
            }
            return r.Name;
        }
        return null;
    }

    // ---- changes from File Explorer's menu and the new-rule window, and what the menu opens the app for

    [DllImport("user32",CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
    static readonly uint ruleChanged=RegisterWindowMessage("FileTint.GlobalRuleChanged.v1");
    IntPtr Message(IntPtr hwnd,int msg,IntPtr w,IntPtr l,ref bool handled){
        if(msg==ruleChanged){Dispatcher.BeginInvoke(new Action(()=>Reload()));handled=true;}
        else if(msg==0x004A && l!=IntPtr.Zero){ // WM_COPYDATA: another start of the app passes its arguments
            var data=Marshal.PtrToStructure<Program.CopyData>(l);
            // arguments are a few paths: UTF-16 text of at most 64 KB
            if(data.Marker==(IntPtr)Program.ArgsMarker && data.Data!=IntPtr.Zero && data.Size>0 && data.Size%2==0 && data.Size<=65536){
                string[] args=Marshal.PtrToStringUni(data.Data,data.Size/2).Split('\n');
                Dispatcher.BeginInvoke(new Action(()=>HandleArgs(args)));
                handled=true;return (IntPtr)1;
            }
        }
        return IntPtr.Zero;
    }
    // rules.ini changed elsewhere. A file that cannot be read now changes nothing here (Flush reads it again).
    bool Reload(){
        RulesFile.Snapshot file;
        try{file=RulesFile.Locked(()=>RulesFile.ReadAll(T.NewRule));}catch(System.IO.IOException){return false;}catch(UnauthorizedAccessException){return false;}
        Take(file);
        return true;
    }
    // rules.ini as read or written: its items and LastColor are taken, and its rules, unless this window has changes to
    // them not written yet. A rule or item that is the same keeps its row, its draft and the selection.
    void Take(RulesFile.Snapshot file){
        var fileRules=file.Rules;var fileItems=file.Items;string last=file.Last;
        // the lines File Explorer cannot read, less those removed here and not written yet
        var kept=OddKept(file.ExcludeOdd,true);
        // what was taken is what Flush compares with (a copy: the editor changes items in place)
        onDisk=new RulesFile.Snapshot{Rules=rulesDirty?onDisk.Rules:fileRules.Select(e=>new RulesFile.Entry{Name=e.Name,Enabled=e.Enabled,Rule=e.Rule.Copy()}).ToList(),
                                      Items=itemsDirty?onDisk.Items:fileItems.Select(i=>i.Copy()).ToList(),Last=itemsDirty?onDisk.Last:last,
                                      Exclude=excludeDirty?onDisk.Exclude:file.Exclude.ToList(),ExcludeOdd=file.ExcludeOdd};
        odd=kept;
        ShowOdd();
        // the excluded folders, unless this window has changes to them not written yet. Lines being typed that are not
        // the folders this window had (a full path as it is saved, anything else as typed) stay, after the file's.
        if(!excludeDirty && !file.Exclude.SequenceEqual(excluded)){
            string Typed(string t){t=t.Trim();return RulesFile.ValidFolder(t)?RulesFile.FolderKey(t):t;}
            var typing=(excludeTyped??new Site[0]).Where(t=>!excluded.Any(s=>SamePath(s.Folder,Typed(t.Folder)))).ToList();
            excluded=file.Exclude.ToList();excludeTyped=typing.Count>0?excluded.Concat(typing).ToArray():null;excludeRow.Count=excluded.Count;
            if(excluding)ShowExclude();
            NoteRules();
        }
        bool changed=false;
        if(!rulesDirty){
            var old=rules.ToList();var next=new List<RuleItem>();
            foreach(var e in fileRules){
                var same=old.FirstOrDefault(r=>r.Name==e.Name && r.Enabled==e.Enabled && r.Saved.Keys()==e.Rule.Keys());
                if(same!=null)old.Remove(same);else same=Track(new RuleItem(e.Name,e.Enabled,e.Rule){Problem=!Valid(e.Rule),Fresh=Blank(e.Rule)});
                next.Add(same);
            }
            if(!next.SequenceEqual(rules)){changed=true;rules.Clear();foreach(var r in next)rules.Add(r);}
        }
        if(!itemsDirty){
            var old=items.ToList();var next=new List<ItemEntry>();
            foreach(var it in fileItems){
                var same=old.FirstOrDefault(e=>SameId(e.Item,it))??old.FirstOrDefault(e=>SamePlace(e.Item,it)); // as Pull
                if(same==null){same=new ItemEntry(it);changed=true;}
                else{
                    old.Remove(same);var o=same.Item;
                    if(o.Path!=it.Path || o.Volume!=it.Volume || o.FileId!=it.FileId || !o.SamePaint(it)){
                        o.Path=it.Path;o.Volume=it.Volume;o.FileId=it.FileId;o.Color=it.Color;o.Text=it.Text;o.Dark=it.Dark;o.DarkText=it.DarkText;o.Skip=it.Skip;
                        o.Gradient=it.Gradient;o.End=it.End;o.DarkEnd=it.DarkEnd;
                        same.Refresh();changed=true;
                    }
                }
                next.Add(same);
            }
            if(!next.SequenceEqual(items)){changed=true;items.Clear();items.AddRange(next);}
            lastColor=last;
        }
        if(!changed)return;
        HideUndo(); // a change from elsewhere ends the undo of a delete: the lists may no longer have its place
        if(current!=null && !rules.Contains(current))current=null;
        if(currentItem!=null && !items.Contains(currentItem))currentItem=null;
        // the excluded folders' line goes with the last rule
        if(excluding && rules.Count==0)excluding=false;
        Rebuild();
        if(currentItem!=null)ShowItem(currentItem);
        else if(current==null && !excluding)ShowEntry(rows.FirstOrDefault(r=>!(r is FolderRow))??(object)rules.FirstOrDefault()??items.FirstOrDefault(),false);
        Refresh();NoteRules();LookUp();
    }
    // "/show <path>": the item, or the deepest folder line around the path, unfolded and in view. "/rule <n>": the rule
    // in [Rule<n>] of the file. "/color <path>": the item, with its colour card in view.
    void HandleArgs(string[] args){
        Reload();
        string verb=args[0],value=args.Length>1?args[1]:"";
        // File Explorer's menu passes a drive's root as "D:"
        if(verb=="/show" && value.Length==2 && value[1]==':')value+="\\";
        object target=null;
        if(verb=="/rule" && int.TryParse(value,out int n)){
            List<RulesFile.Entry> file;
            try{file=RulesFile.Locked(()=>RulesFile.ReadAll(T.NewRule)).Rules;}catch(System.IO.IOException){file=new List<RulesFile.Entry>();}catch(UnauthorizedAccessException){file=new List<RulesFile.Entry>();}
            if(n>=1 && n<=file.Count){
                var e=file[n-1];
                target=rules.FirstOrDefault(r=>r.Name==e.Name && r.Enabled==e.Enabled && r.Saved.Keys()==e.Rule.Keys())??rules.FirstOrDefault(r=>r.Name==e.Name);
            }
        }
        else if(verb=="/show" || verb=="/color")target=items.FirstOrDefault(e=>SamePath(e.Item.Where,value) || SamePath(e.Item.Path,value));
        if(target!=null){
            Reveal(target is RuleItem r?r.Saved.Folder:((ItemEntry)target).Folder);Rebuild();Select(target);editing=true;Layout();
            if(verb=="/color")Dispatcher.BeginInvoke(new Action(()=>ColorCard.BringIntoView()),DispatcherPriority.Loaded);
        }
        else if(verb=="/show" && RulesFile.ValidFolder(value)){
            string key=rules.SelectMany(r=>r.Saved.Sites().Select(s=>s.Folder)).Concat(items.Select(e=>e.Folder)).Where(f=>RulesFile.ValidFolder(f) && (SamePath(f,value) || Within(value,f)))
                            .OrderByDescending(f=>f.Length).FirstOrDefault();
            if(key==null)return;
            Reveal(key);Rebuild();
            var line=rows.OfType<FolderRow>().FirstOrDefault(f=>SamePath(f.Key,key));
            if(line==null)return;
            editing=false;Layout();
            RuleList.UpdateLayout();RuleList.ScrollIntoView(line);(RuleList.ItemContainerGenerator.ContainerFromItem(line) as ListBoxItem)?.Focus();
        }
    }

    // ---- picker: ring (hue) and square, drawn into one bitmap. No guides or recommendations: the user picks freely.
    const int Size=270, Outer=133, Inner=111, CMax=120;
    static readonly int Side=(int)Math.Floor(Inner*1.38), SquareLeft=(int)Math.Round(Size/2.0-Side/2.0), SquareTop=SquareLeft;
    WriteableBitmap bitmap;
    bool hctMode, settingFromPicker;
    double pickHue, pickA, pickB; // HSV: saturation 0..1, value 0..1; HCT: chroma 0..120, tone 0..100
    static readonly Dictionary<string,int[]> squares=new Dictionary<string,int[]>();
    static readonly Dictionary<bool,int[]> rings=new Dictionary<bool,int[]>();
    string dragging;
    // the code box the picker edits
    TextBox EditedBox(){return EditText.IsChecked==true?TextHex:EditDarkBack.IsChecked==true?DarkHex:EditDarkText.IsChecked==true?DarkTextHex:
                               EditEnd.IsChecked==true?EndHex:EditDarkEnd.IsChecked==true?DarkEndHex:Hex;}
    static int[] Ring(bool hct){
        int[] px;if(rings.TryGetValue(hct,out px))return px;
        int[] col=new int[360];for(int i=0;i<360;i++)col[i]=hct?ColorMath.FromHct(i,60,68):ColorMath.FromHsv(i,1,1);
        px=new int[Size*Size];double c=Size/2.0;
        for(int y=0;y<Size;y++)for(int x=0;x<Size;x++){
            double dx=x+0.5-c,dy=c-(y+0.5),r=Math.Sqrt(dx*dx+dy*dy);
            if(r<=Outer&&r>=Inner){int h=(int)Math.Floor(((90-Math.Atan2(dy,dx)*180/Math.PI)%360+360)%360);px[y*Size+x]=unchecked((int)0xFF000000)|col[h];}
        }
        return rings[hct]=px;
    }
    static int[] Square(bool hct,double hue){
        int h=(int)Math.Round(hue)%360;string key=(hct?"c":"v")+h;int[] px;
        if(squares.TryGetValue(key,out px))return px;
        if(squares.Count>80)squares.Clear();
        px=new int[Side*Side];
        for(int y=0;y<Side;y++)for(int x=0;x<Side;x++){
            int c=hct?ColorMath.HctExact(h,(x+0.5)/Side*CMax,100-(y+0.5)/Side*100):ColorMath.FromHsv(h,(x+0.5)/Side,1-(y+0.5)/Side);
            if(c<0){int g=((x>>3)+(y>>3))%2==1?0xE0E0DA:0xEEEEE8;c=g;} // sRGB cannot show this HCT colour
            px[y*Side+x]=unchecked((int)0xFF000000)|c;
        }
        return squares[key]=px;
    }
    void Draw(){
        int[] buffer=(int[])Ring(hctMode).Clone(),sq=Square(hctMode,pickHue);
        for(int y=0;y<Side;y++)Array.Copy(sq,y*Side,buffer,(SquareTop+y)*Size+SquareLeft,Side);
        bitmap.WritePixels(new Int32Rect(0,0,Size,Size),buffer,Size*4,0);
        double a=(90-pickHue)*Math.PI/180,rm=(Outer+Inner)/2.0;
        Point ring=new Point(Size/2.0+rm*Math.Cos(a),Size/2.0-rm*Math.Sin(a));
        double sx=hctMode?Math.Min(pickA,CMax)/CMax:pickA,sy=hctMode?(100-pickB)/100:1-pickB;
        Point square=new Point(SquareLeft+sx*Side,SquareTop+sy*Side);
        Place("RingMark",ring);Place("SquareMark",square);
        // the keyboard stops sit on the marks; the focused one gets a dashed circle
        Put(RingKey,ring);Put(SquareKey,square);
        bool onRing=RingKey.IsKeyboardFocused,onSquare=SquareKey.IsKeyboardFocused;
        FocusMark.Visibility=onRing || onSquare?Visibility.Visible:Visibility.Collapsed;
        Put(FocusMark,onRing?ring:square);
        string now=hctMode?T.Now(true,pickHue,pickA,pickB):T.Now(false,pickHue,pickA*100,pickB*100);
        string[] names=T.AxisNames(hctMode);
        AxisName0.Text=names[0];AxisName1.Text=names[1];AxisName2.Text=names[2];
        AxisValue0.Text=string.Format("{0:0}°",pickHue);
        AxisValue1.Text=string.Format("{0:0}",hctMode?pickA:pickA*100);AxisValue2.Text=string.Format("{0:0}",hctMode?pickB:pickB*100);
        Axis.Text=onRing?T.OnRing:onSquare?T.OnSquare(hctMode):T.About(hctMode);
        ShowTarget();
        // screen readers read the current values on the two stops
        AutomationProperties.SetHelpText(RingKey,now);AutomationProperties.SetHelpText(SquareKey,now);
    }
    void Place(string name,Point p){foreach(string part in new[]{"Outer","Inner"})Put(Find<Ellipse>(name+part),p);}
    static void Put(FrameworkElement e,Point p){Canvas.SetLeft(e,p.X-e.Width/2);Canvas.SetTop(e,p.Y-e.Height/2);}
    // take the edited colour's coordinates in the current colour space
    void LoadPicker(){
        TextBox box=EditedBox();
        if(!RulesFile.ValidColor(box.Text)){Draw();return;}
        int c=ParseColor(box.Text);
        if(hctMode){double h,ch,t;ColorMath.ToHct(c,out h,out ch,out t);if(ch>0.5)pickHue=h;pickA=ch;pickB=t;}
        else{double h,s,v;ColorMath.ToHsv(c,out h,out s,out v);if(s>0.001&&v>0.001)pickHue=h;pickA=s;pickB=v;}
        Draw();
    }
    void PickAt(Point p){
        double c=Size/2.0;
        if(dragging=="ring")pickHue=((90-Math.Atan2(c-p.Y,p.X-c)*180/Math.PI)%360+360)%360;
        else{
            double u=Math.Max(0,Math.Min(1,(p.X-SquareLeft)/Side)),v=Math.Max(0,Math.Min(1,1-(p.Y-SquareTop)/Side));
            if(hctMode){pickA=u*CMax;pickB=v*100;}else{pickA=u;pickB=v;}
        }
        ApplyPick();
    }
    // the colour at the picked hue and square position goes into the edited code box
    void ApplyPick(){
        int color;
        if(hctMode){
            color=ColorMath.FromHct(pickHue,pickA,pickB);
            // outside sRGB: move the mark to the chroma actually shown, at the same hue and tone
            if(ColorMath.HctExact(pickHue,pickA,pickB)<0){double h,ch,t;ColorMath.ToHct(color,out h,out ch,out t);pickA=ch;}
        }else color=ColorMath.FromHsv(pickHue,pickA,pickB);
        settingFromPicker=true;
        TextBox box=EditedBox();
        if(box==TextHex)ThemeText.IsChecked=false;else if(box==DarkTextHex)DarkThemeText.IsChecked=false;
        box.Text=HexOf(color);
        settingFromPicker=false;
        Draw();
    }
    // arrow keys on a keyboard stop: the ring turns the hue 1° (Shift 10°); the square moves saturation or chroma across
    // and value or tone up and down by 1 (Shift 10), in percent for HSV. Other keys are left to the window.
    bool Nudge(bool ring,Key key,bool big){
        double step=big?10:1;
        if(ring){
            if(key==Key.Left || key==Key.Down)pickHue=((pickHue-step)%360+360)%360;
            else if(key==Key.Right || key==Key.Up)pickHue=(pickHue+step)%360;
            else return false;
        }else{
            double across=hctMode?CMax:1,unit=hctMode?1:0.01,top=hctMode?100:1;
            if(key==Key.Left)pickA=Math.Max(0,pickA-step*unit);
            else if(key==Key.Right)pickA=Math.Min(across,pickA+step*unit);
            else if(key==Key.Up)pickB=Math.Min(top,pickB+step*unit);
            else if(key==Key.Down)pickB=Math.Max(0,pickB-step*unit);
            else return false;
        }
        ApplyPick();
        return true;
    }
    void HookPicker(){
        bitmap=new WriteableBitmap(Size,Size,96,96,PixelFormats.Bgra32,null);
        Picker.Source=bitmap;
        Picker.MouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e){
            Point p=e.GetPosition(Picker);double c=Size/2.0,r=Math.Sqrt((p.X-c)*(p.X-c)+(p.Y-c)*(p.Y-c));
            if(r>=Inner-6&&r<=Outer+8)dragging="ring";
            else if(p.X>=SquareLeft-4&&p.X<=SquareLeft+Side+4&&p.Y>=SquareTop-4&&p.Y<=SquareTop+Side+4)dragging="square";
            else return;
            Picker.CaptureMouse();PickAt(p);e.Handled=true;
        };
        Picker.MouseMove+=delegate(object s,MouseEventArgs e){if(dragging!=null&&Picker.IsMouseCaptured)PickAt(e.GetPosition(Picker));};
        Picker.MouseLeftButtonUp+=delegate{dragging=null;Picker.ReleaseMouseCapture();};
        Picker.LostMouseCapture+=delegate{dragging=null;};
        foreach(Thumb key in new[]{RingKey,SquareKey}){
            bool onRing=key==RingKey;
            key.GotKeyboardFocus+=delegate{Draw();};
            key.LostKeyboardFocus+=delegate{Draw();};
            key.KeyDown+=delegate(object s,KeyEventArgs e){if(Nudge(onRing,e.Key,(Keyboard.Modifiers&ModifierKeys.Shift)!=0))e.Handled=true;};
        }
        ModeHsv.Checked+=delegate{hctMode=false;LoadPicker();};
        ModeHct.Checked+=delegate{hctMode=true;LoadPicker();};
        foreach(var edit in new[]{EditBack,EditText,EditDarkBack,EditDarkText,EditEnd,EditDarkEnd})edit.Checked+=delegate{LoadPicker();};
    }
}

internal static class Program {
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool SetProp(IntPtr hwnd,string name,IntPtr data);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern IntPtr GetProp(IntPtr hwnd,string name);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern IntPtr RemoveProp(IntPtr hwnd,string name);
    delegate bool EachWindow(IntPtr hwnd,IntPtr data);
    [DllImport("user32")] static extern bool EnumWindows(EachWindow each,IntPtr data);
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32")] static extern bool ShowWindow(IntPtr hwnd,int show);
    [DllImport("user32")] static extern IntPtr SendMessageTimeout(IntPtr hwnd,int msg,IntPtr w,ref CopyData l,int flags,int timeout,out IntPtr result);
    [StructLayout(LayoutKind.Sequential)] internal struct CopyData {public IntPtr Marker;public int Size;public IntPtr Data;}
    public const int ArgsMarker=0x46544131; // WM_COPYDATA from another start of this app: its arguments, one per line
    // The settings window and the new-rule window carry a window property by these names (File Explorer's helper looks
    // for SettingsMark too): found by it, they are found whatever language their titles are in. Taken off as the window
    // goes, as Windows asks of a property named by a string.
    public const string SettingsMark="FileTint.SettingsWindow",NewRuleMark="FileTint.NewRuleWindow";
    public static void Mark(Window window,string mark){
        var source=HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
        SetProp(source.Handle,mark,(IntPtr)1);
        source.AddHook((IntPtr hwnd,int msg,IntPtr w,IntPtr l,ref bool handled)=>{if(msg==0x0002)RemoveProp(hwnd,mark);return IntPtr.Zero;}); // WM_DESTROY
    }
    // the light theme: the window's text dark (high contrast keeps its own colours)
    public static bool Light(Window window){return !SystemParameters.HighContrast && window.Foreground is SolidColorBrush text && text.Color.R<128;}
    // Windows' grey for secondary text in the light theme (#9E000000) comes out on the window as light as #8F9090, about
    // 3.2:1 against it: in its place a darker one there. MinorTextBrush (the colour's axis names and the folded line's
    // count) is that grey too there, Windows' fainter one in the dark theme. The theme follows Windows while the window is
    // open, and so does this, by the window's text colour
    public static void FollowGrey(Window window){
        void Set(){
            var app=Application.Current.Resources;
            if(Light(window)){var grey=new SolidColorBrush(Color.FromArgb(0xBC,0,0,0));app["TextFillColorSecondaryBrush"]=grey;app["MinorTextBrush"]=grey;}
            else{app.Remove("TextFillColorSecondaryBrush");app["MinorTextBrush"]=app["TextFillColorTertiaryBrush"];}
        }
        DependencyPropertyDescriptor.FromProperty(Control.ForegroundProperty,typeof(Window)).AddValueChanged(window,delegate{window.Dispatcher.InvokeAsync(Set);});
        Set();
    }
    // the top-level windows that carry this mark
    public static List<IntPtr> Marked(string mark){
        var found=new List<IntPtr>();
        EnumWindows((hwnd,data)=>{if(GetProp(hwnd,mark)!=IntPtr.Zero)found.Add(hwnd);return true;},IntPtr.Zero);
        return found;
    }
    // The language picked with the globe button ("" Windows'): kept, and the app opened again with it once this one has
    // closed (ReopenIn, null for none)
    public static string ReopenIn;
    public static void KeepLanguage(string code){
        using(var key=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\FileTint")){
            if(code.Length>0)key.SetValue("SettingsLanguage",code);else key.DeleteValue("SettingsLanguage",false);
        }
    }
    // Framework text (a text box's menu) in the language shown, and with a language picked in the app, times and the
    // calendar in its ways too (no "오후" in Japanese). The menus and tool tips, which do not take a window's font, are told
    // the language the text is in when it has its XmlLanguage (Japanese: kanji in Japanese forms there too).
    static void UseLanguage(){
        // with its country: the framework's Portuguese is only pt-BR, and its Chinese is found from zh-CN, not from zh
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture=System.Globalization.CultureInfo.CurrentUICulture=System.Globalization.CultureInfo.CreateSpecificCulture(T.Language);
        if(T.Picked.Length>0 && System.Globalization.CultureInfo.CurrentCulture.TwoLetterISOLanguageName!=T.Language)
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture=System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.CreateSpecificCulture(T.Language);
        if(T.XmlLanguage!=null)FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),new FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage(T.XmlLanguage)));
    }
    // brings the window with this mark forward, restored if it is minimized; zero when there is none
    public static IntPtr Raise(string mark){
        var hwnd=Marked(mark).FirstOrDefault();
        if(hwnd!=IntPtr.Zero){if(IsIconic(hwnd))ShowWindow(hwnd,9);SetForegroundWindow(hwnd);}
        return hwnd;
    }
    // A text box's clear button (Windows 11 controls) has only its glyph for a name: it takes its box's name, and keeps
    // up with it ("‘규칙 이름’ 칸 지우기"). The button shows only while its box has the keyboard, and a box hidden at first
    // has no button before it is shown: named then. The day and size number boxes have none (as Windows 11's number box):
    // it would cover most of their few digits. A value set here wins over the template's trigger that shows it.
    static void NameClearButton(object sender,RoutedEventArgs e){
        var box=(TextBox)sender;
        bool number=box.Name is "Days" or "Days2" or "SizeValue" or "SizeValue2";
        void Walk(DependencyObject d){
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(d);i++){
                var c=VisualTreeHelper.GetChild(d,i);
                if(c is Button n && number)n.Visibility=Visibility.Collapsed;
                else if(c is Button b && !BindingOperations.IsDataBound(b,AutomationProperties.NameProperty))
                    b.SetBinding(AutomationProperties.NameProperty,new Binding{Source=box,Path=new PropertyPath(AutomationProperties.NameProperty),StringFormat=T.ClearBox});
                Walk(c);
            }
        }
        Walk(box);
    }
    // "/newrule <path>", "/newrulein <folder>": the new-rule window. "/show <path>", "/rule <n>", "/color <path>": the
    // settings window, shown where File Explorer's menu asks (MainWindow.HandleArgs); a window already open is brought
    // forward and shows it.
    [STAThread] static void Main(string[] args){
        UseLanguage();
        EventManager.RegisterClassHandler(typeof(TextBox),UIElement.GotKeyboardFocusEvent,new RoutedEventHandler(NameClearButton),true);
        if(args.Length>0 && (args[0]=="/newrule" || args[0]=="/newrulein")){NewRuleWindow.Run(args.Length>1?args[1]:"",args[0]=="/newrulein");return;}
        using(var singleton=new Mutex(true,@"Local\FileTintSettings",out bool owns)){
            if(!owns){
                var existing=Raise(SettingsMark);
                if(existing!=IntPtr.Zero && args.Length>0){
                    string text=string.Join("\n",args);
                    var data=new CopyData{Marker=(IntPtr)ArgsMarker,Size=text.Length*2,Data=Marshal.StringToHGlobalUni(text)};
                    try{SendMessageTimeout(existing,0x004A,IntPtr.Zero,ref data,0x0002,5000,out _);}finally{Marshal.FreeHGlobal(data.Data);}
                }
                return;
            }
            // a new-rule window that did not close (the app was ended) leaves its preview: File Explorer would go on
            // painting with it
            if(Mutex.TryOpenExisting(NewRuleWindow.MutexName,out Mutex other))other.Dispose();
            else try{RulesFile.DeletePreview();}catch(System.IO.IOException){}catch(UnauthorizedAccessException){}
            // a rules file that is there but cannot be read: the app does not open, so it never shows (and saves) none
            RulesFile.Snapshot first;
            try{first=RulesFile.Locked(()=>RulesFile.ReadAll(T.NewRule));}
            catch(Exception e) when(e is System.IO.IOException || e is UnauthorizedAccessException){MessageWindow.Tell(null,T.ReadFailed,T.ReadFailedBody+"\n\n"+e.Message);return;}
            // Windows 11 controls in the light or dark theme Windows uses, following it while the window is open
            var app=new Application{ThemeMode=ThemeMode.System};
            app.Run(new MainWindow(args,first));
        }
        if(ReopenIn!=null){KeepLanguage(ReopenIn);System.Diagnostics.Process.Start(Environment.ProcessPath);}
    }
}
}
