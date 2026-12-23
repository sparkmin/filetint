using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace FileTintSettings {

// A box of names shown as chips, drawn like a text box. Enter adds what was typed, and so does leaving the box; × or
// Backspace in an empty box takes one off; a name already there is not added twice. What is typed and not a chip yet
// counts as the next name (Names), so the rule follows the typing as the plain text box did. A name with a character no
// file name can have (\ / : * ? " < > |, or a control character) stays typed and does not count (BadTyping): the
// typing before it counts in its place (Kept), so the rule stays as it was.
// UI Automation sees one value, the names joined by '|'; setting it replaces them. The typing box is <Name>Text.
internal sealed class ChipField : Border {
    static readonly char[] Forbidden="\\/:*?\"<>|".ToCharArray();
    readonly WrapPanel panel=new WrapPanel();
    readonly TextBox input=new TextBox();
    readonly TextBlock placeholder=new TextBlock();
    readonly List<string> chips=new List<string>();
    bool bad,quiet;
    // what a name becomes when it is added (an extension loses its leading dots and capitals), and how its chip shows it
    public Func<string,string> Normalize=s=>s;
    public Func<string,string> Show=s=>s;
    public event EventHandler Changed;
    public string Placeholder{get{return placeholder.Text;}set{placeholder.Text=value;}}
    // a red border: the names do not make a valid condition, or what is typed cannot be a name
    public bool Bad{get{return bad;}set{if(bad==value)return;bad=value;Restyle();}}
    public IReadOnlyList<string> Chips{get{return chips;}}
    // what is typed and not a chip yet, as written (kept in the rule's draft)
    public string Typed{get{return input.Text;}set{quiet=true;kept="";input.Text=value;quiet=false;}}
    // the last typing that could be a name, cleaned: it counts while what is typed cannot be one (kept in the draft too)
    public string Kept{get{return kept;}set{kept=value;}}
    string kept="";

    static readonly ControlTemplate bare=Bare();
    // the typing box draws only its text: the field draws the box
    static ControlTemplate Bare(){
        var template=new ControlTemplate(typeof(TextBox));
        var host=new FrameworkElementFactory(typeof(ScrollViewer),"PART_ContentHost");
        host.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty,ScrollBarVisibility.Hidden);
        host.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty,ScrollBarVisibility.Hidden);
        host.SetValue(FocusableProperty,false);
        template.VisualTree=host;template.Seal();
        return template;
    }

    public ChipField(){
        CornerRadius=new CornerRadius(4);MinHeight=32;SnapsToDevicePixels=true;
        input.Template=bare;input.MinWidth=48;input.MinHeight=0;input.Height=24;input.Margin=new Thickness(2);input.Padding=new Thickness(4,0,4,0);
        input.BorderThickness=new Thickness(0);input.Background=Brushes.Transparent;input.VerticalContentAlignment=VerticalAlignment.Center;
        placeholder.IsHitTestVisible=false;placeholder.VerticalAlignment=VerticalAlignment.Center;placeholder.Margin=new Thickness(8,0,0,0);
        placeholder.TextTrimming=TextTrimming.CharacterEllipsis;
        var grid=new Grid();grid.Children.Add(panel);grid.Children.Add(placeholder);Child=grid;
        panel.Children.Add(input);
        // a long name wraps to a line of its own instead of running past the box
        panel.SizeChanged+=delegate{input.MaxWidth=Math.Max(input.MinWidth,panel.ActualWidth-4);};
        input.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Enter){Commit();e.Handled=true;}
            else if(e.Key==Key.Back && input.Text.Length==0 && chips.Count>0){chips.RemoveAt(chips.Count-1);Rebuild();Raise();e.Handled=true;}
        };
        input.TextChanged+=delegate{if(!BadTyping)kept=Clean(input.Text);ShowPlaceholder();if(!quiet)Raise();};
        IsKeyboardFocusWithinChanged+=delegate{if(!IsKeyboardFocusWithin)Commit();Restyle();};
        IsEnabledChanged+=delegate{Restyle();};
        MouseEnter+=delegate{Restyle();};MouseLeave+=delegate{Restyle();};
        // a click on the box or a chip (not its ×) puts the caret at the end of the typing
        MouseLeftButtonDown+=(s,e)=>{if(!IsEnabled)return;input.Focus();input.CaretIndex=input.Text.Length;e.Handled=true;};
        Restyle();
    }
    // the typing box's automation id follows the field's name, which XAML sets after the field is initialized
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e){
        base.OnPropertyChanged(e);
        if(e.Property==NameProperty)AutomationProperties.SetAutomationId(input,Name+"Text");
    }
    // the typing box takes the keyboard, the caret after what is typed
    public void FocusTyping(){input.Focus();input.CaretIndex=input.Text.Length;}
    // the screen reader's name for the field and its typing box
    public void Label(string name){AutomationProperties.SetName(this,name);AutomationProperties.SetName(input,name);}

    string Clean(string text){return Normalize(text.Trim());}
    static bool Allowed(string name){return name.IndexOfAny(Forbidden)<0 && name.All(c=>c>=32);}
    public bool BadTyping{get{string t=Clean(input.Text);return t.Length>0 && !Allowed(t);}}
    public string[] Names(){
        string t=BadTyping?kept:Clean(input.Text);
        return t.Length>0 && !chips.Contains(t)?chips.Append(t).ToArray():chips.ToArray();
    }
    // replaces the names (what is typed too); a name that cannot be one is left out
    public void Set(IEnumerable<string> names){
        chips.Clear();
        foreach(string n in names.Select(Clean))if(n.Length>0 && Allowed(n) && !chips.Contains(n))chips.Add(n);
        Typed="";Rebuild();Raise();
    }
    void Commit(){
        string t=Clean(input.Text);
        if(t.Length>0 && !Allowed(t))return;
        if(t.Length>0 && !chips.Contains(t)){chips.Add(t);Rebuild();}
        if(input.Text.Length>0)input.Text=""; // raises Changed
    }
    void Raise(){Changed?.Invoke(this,EventArgs.Empty);}
    void ShowPlaceholder(){placeholder.Visibility=chips.Count==0 && input.Text.Length==0?Visibility.Visible:Visibility.Collapsed;}

    // the chips before the typing box, which stays in place (taking it out would take its keyboard focus)
    void Rebuild(){
        while(panel.Children.Count>1)panel.Children.RemoveAt(0);
        for(int i=0;i<chips.Count;i++)panel.Children.Insert(i,Chip(chips[i]));
        ShowPlaceholder();
    }
    UIElement Chip(string name){
        var remove=new Button{Content=new TextBlock{Text="",FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),FontSize=8},
            Width=16,Height=16,MinWidth=0,MinHeight=0,Padding=new Thickness(0),Margin=new Thickness(8,0,0,0),
            Background=Brushes.Transparent,BorderThickness=new Thickness(0),Focusable=false,VerticalAlignment=VerticalAlignment.Center};
        remove.SetResourceReference(Control.ForegroundProperty,"TextFillColorSecondaryBrush");
        AutomationProperties.SetName(remove,T.Remove(Show(name)));
        remove.Click+=delegate{
            chips.Remove(name);Rebuild();Raise();
            if(IsEnabled){input.Focus();input.CaretIndex=input.Text.Length;}
        };
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        row.Children.Add(new TextBlock{Text=Show(name),VerticalAlignment=VerticalAlignment.Center});
        row.Children.Add(remove);
        var chip=new Border{Child=row,Height=24,Margin=new Thickness(2),Padding=new Thickness(8,0,4,0),CornerRadius=new CornerRadius(4),BorderThickness=new Thickness(1)};
        chip.SetResourceReference(BackgroundProperty,"SubtleFillColorSecondaryBrush");
        chip.SetResourceReference(BorderBrushProperty,"ControlStrokeColorDefaultBrush");
        return chip;
    }
    // the look of the Windows 11 text box: its fill, its border (an accent line under it while typing), red when Bad
    void Restyle(){
        bool focus=IsKeyboardFocusWithin && IsEnabled,thick=focus && !bad;
        SetResourceReference(BackgroundProperty,!IsEnabled?"TextControlBackgroundDisabled":focus?"TextControlBackgroundFocused":IsMouseOver?"TextControlBackgroundPointerOver":"TextControlBackground");
        SetResourceReference(BorderBrushProperty,bad && IsEnabled?"SystemFillColorCriticalBrush":!IsEnabled?"TextControlBorderBrushDisabled":
                                                 focus?"TextControlElevationBorderFocusedBrush":"TextControlElevationBorderBrush");
        BorderThickness=thick?new Thickness(1,1,1,2):new Thickness(1);
        Padding=thick?new Thickness(1,1,1,0):new Thickness(1);
        SetResourceReference(TextElement.ForegroundProperty,IsEnabled?"TextFillColorPrimaryBrush":"TextFillColorDisabledBrush");
        placeholder.SetResourceReference(TextBlock.ForegroundProperty,IsEnabled?"TextControlPlaceholderForeground":"TextFillColorDisabledBrush");
    }

    protected override AutomationPeer OnCreateAutomationPeer(){return new Peer(this);}
    sealed class Peer : FrameworkElementAutomationPeer, IValueProvider {
        public Peer(ChipField owner):base(owner){}
        ChipField Field{get{return (ChipField)Owner;}}
        protected override string GetClassNameCore(){return nameof(ChipField);}
        protected override AutomationControlType GetAutomationControlTypeCore(){return AutomationControlType.Group;}
        public override object GetPattern(PatternInterface pattern){return pattern==PatternInterface.Value?this:base.GetPattern(pattern);}
        public bool IsReadOnly{get{return !Field.IsEnabled;}}
        public string Value{get{return string.Join("|",Field.Names());}}
        public void SetValue(string value){
            if(!Field.IsEnabled)throw new ElementNotEnabledException();
            Field.Set(value.Split('|'));
        }
    }
}
}
