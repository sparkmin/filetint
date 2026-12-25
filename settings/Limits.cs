using System;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace FileTintSettings {

// "Change limits" under the list: how many rules and items painted directly there can be. A limit cannot be less than
// there are now (nor less than 1), or more than File Explorer is still quick with (TopRules, TopItems: measured).
// "Use defaults" fills in 100 and 500; Save writes the two numbers.
internal sealed class LimitsWindow : Window {
    readonly Func<int> rulesNow, itemsNow;
    readonly TextBox rulesBox=Field("LimitRules"), itemsBox=Field("LimitItems");
    readonly TextBlock rulesNote=Note("LimitRulesNote"), itemsNote=Note("LimitItemsNote");
    readonly Button save=new Button{Content=T.Save,MinWidth=96,Height=32,IsDefault=true};
    int rules, items;              // the numbers typed, when they can be the limits
    int rulesThere, itemsThere;    // the rules and items in rules.ini when Save last read it

    public LimitsWindow(Func<int> rulesNow,Func<int> itemsNow){
        this.rulesNow=rulesNow;this.itemsNow=itemsNow;
        Title=T.ChangeLimits;Width=400;SizeToContent=SizeToContent.Height;ResizeMode=ResizeMode.NoResize;FontSize=14;
        if(T.Font!=null)FontFamily=new System.Windows.Media.FontFamily(T.Font);
        WindowStartupLocation=WindowStartupLocation.CenterOwner;ShowInTaskbar=false;

        var body=new StackPanel();
        body.Children.Add(Line(T.Rules,rulesBox));body.Children.Add(rulesNote);
        body.Children.Add(Line(T.LimitItems,itemsBox));body.Children.Add(itemsNote);
        var note=new TextBlock{Text=MainWindow.KeepWords(T.LimitsNote),TextWrapping=TextWrapping.Wrap,FontSize=12,Margin=new Thickness(0,8,0,0)};
        note.SetResourceReference(TextBlock.ForegroundProperty,"TextFillColorSecondaryBrush");
        body.Children.Add(note);
        var bodyBox=new Border{Padding=new Thickness(24,8,24,24),BorderThickness=new Thickness(0,1,0,1),Child=body};
        bodyBox.SetResourceReference(Border.BackgroundProperty,"LayerFillColorDefaultBrush");
        bodyBox.SetResourceReference(Border.BorderBrushProperty,"CardStrokeColorDefaultBrush");

        var defaults=new Button{Content=T.Defaults,Height=32,Padding=new Thickness(12,0,12,0)};
        var cancel=new Button{Content=T.Cancel,MinWidth=96,Height=32,Margin=new Thickness(8,0,0,0),IsCancel=true};
        save.SetResourceReference(StyleProperty,"AccentButtonStyle");
        AutomationProperties.SetAutomationId(defaults,"LimitsDefaults");AutomationProperties.SetAutomationId(save,"LimitsSave");AutomationProperties.SetAutomationId(cancel,"LimitsCancel");
        var right=new StackPanel{Orientation=Orientation.Horizontal};right.Children.Add(save);right.Children.Add(cancel);
        var foot=new DockPanel{Margin=new Thickness(24,20,24,20),LastChildFill=false};
        DockPanel.SetDock(defaults,Dock.Left);DockPanel.SetDock(right,Dock.Right);
        foot.Children.Add(defaults);foot.Children.Add(right);
        var all=new DockPanel();DockPanel.SetDock(foot,Dock.Bottom);all.Children.Add(foot);all.Children.Add(bodyBox);
        Content=all;

        rulesBox.Text=RulesFile.MaxRules.ToString(CultureInfo.InvariantCulture);
        itemsBox.Text=RulesFile.MaxItems.ToString(CultureInfo.InvariantCulture);
        // what Save last read of rules.ini counts until the numbers are typed again (Save reads it again then)
        rulesBox.TextChanged+=delegate{rulesThere=itemsThere=0;Check();};itemsBox.TextChanged+=delegate{rulesThere=itemsThere=0;Check();};
        defaults.Click+=delegate{
            rulesBox.Text=RulesFile.DefaultMaxRules.ToString(CultureInfo.InvariantCulture);
            itemsBox.Text=RulesFile.DefaultMaxItems.ToString(CultureInfo.InvariantCulture);
        };
        // Written under the rules lock, so the new-rule window and File Explorer's menu add nothing meanwhile, and only when
        // rules.ini (read with the limits still in force) and the list hold no more: a limit below what is there (added
        // elsewhere while this was open, or deleted in the list but not written yet) would drop the rest at the next save
        save.Click+=delegate{
            try{
                bool done=RulesFile.Locked(()=>{
                    var file=RulesFile.ReadAll(T.NewRule);
                    rulesThere=file.Rules.Count;itemsThere=file.ItemSections;
                    Check();
                    if(save.IsEnabled)RulesFile.SetLimits(rules,items);
                    return save.IsEnabled;
                });
                if(done)DialogResult=true;
            }catch(Exception e){MessageWindow.Tell(this,T.SaveFailed,e.Message);}
        };
        Loaded+=delegate{rulesBox.Focus();rulesBox.SelectAll();};
        Check();
    }
    static TextBox Field(string id){
        var box=new TextBox{Width=88,MaxLength=6,TextAlignment=TextAlignment.Right};
        AutomationProperties.SetAutomationId(box,id);
        return box;
    }
    static TextBlock Note(string id){
        var note=new TextBlock{FontSize=12,TextAlignment=TextAlignment.Right,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,8)};
        AutomationProperties.SetAutomationId(note,id);
        return note;
    }
    static DockPanel Line(string label,TextBox box){
        AutomationProperties.SetName(box,label);
        var line=new DockPanel{Margin=new Thickness(0,8,0,0)};
        DockPanel.SetDock(box,Dock.Right);line.Children.Add(box);
        line.Children.Add(new TextBlock{Text=label,VerticalAlignment=VerticalAlignment.Center});
        return line;
    }
    void Check(){
        bool rulesOk=Take(rulesBox,rulesNote,Math.Max(rulesNow(),rulesThere),RulesFile.TopRules,out rules);
        bool itemsOk=Take(itemsBox,itemsNote,Math.Max(itemsNow(),itemsThere),RulesFile.TopItems,out items);
        save.IsEnabled=rulesOk && itemsOk;
    }
    // The number typed in a field (digits, with or without a comma, or another language's point, space or apostrophe,
    // before each three from the right), or why it cannot be the limit: said under the field, which is outlined in red,
    // and given to screen readers as the field's help text.
    static bool Take(TextBox box,TextBlock note,int now,int top,out int value){
        string error=null,text=box.Text.Trim();
        value=0;
        if(!Regex.IsMatch(text,@"\A([0-9]+|[0-9]{1,3}([,. \u00A0\u202F'’][0-9]{3})+)\z") || !int.TryParse(Regex.Replace(text,"[^0-9]",""),NumberStyles.None,CultureInfo.InvariantCulture,out value))error=T.LimitNumber;
        else if(value<Math.Max(now,1))error=now>0?T.LimitBelow(now):T.LimitLeast;
        else if(value>top)error=T.LimitAbove(top);
        note.Text=MainWindow.KeepWords(error??T.LimitNow(now,top));
        AutomationProperties.SetHelpText(box,error??T.LimitNow(now,top));
        note.SetResourceReference(TextBlock.ForegroundProperty,error!=null?"SystemFillColorCriticalBrush":"TextFillColorSecondaryBrush");
        if(error!=null)box.SetResourceReference(Control.BorderBrushProperty,"SystemFillColorCriticalBrush");else box.ClearValue(Control.BorderBrushProperty);
        // red while focused or pointed at too: the Fluent template draws the border with these brushes then
        foreach(var key in new[]{"TextControlBorderBrushFocused","TextControlBorderBrushPointerOver"}){
            if(error!=null)box.Resources[key]=box.FindResource("SystemFillColorCriticalBrush");else box.Resources.Remove(key);
        }
        return error==null;
    }
}
}
