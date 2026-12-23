using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace FileTintSettings {

// The app's messages, in place of Windows' message box: in the app's language and fonts (Windows' box has its buttons in
// Windows' language, and on Korean Windows no Japanese forms of some kanji) and in its theme. Laid out as the limits
// window: the text on the layer, the buttons under it on the right. With no window to sit over (the rules unreadable at
// start) it is centred on the screen and shown in the taskbar.
internal sealed class MessageWindow : Window {
    MessageWindow(Window owner,string title,string text,string yes,string no){
        Title=title;Width=440;SizeToContent=SizeToContent.Height;ResizeMode=ResizeMode.NoResize;FontSize=14;
        if(Application.Current==null)ThemeMode=ThemeMode.System; // the app's theme is not there yet
        if(T.Font!=null)FontFamily=new System.Windows.Media.FontFamily(T.Font);
        if(owner!=null){Owner=owner;WindowStartupLocation=WindowStartupLocation.CenterOwner;ShowInTaskbar=false;}
        else WindowStartupLocation=WindowStartupLocation.CenterScreen;

        var words=new TextBlock{Text=MainWindow.KeepWords(text),TextWrapping=TextWrapping.Wrap};
        AutomationProperties.SetAutomationId(words,"MessageText");
        var bodyBox=new Border{Padding=new Thickness(24,16,24,20),BorderThickness=new Thickness(0,1,0,1),Child=words};
        bodyBox.SetResourceReference(Border.BackgroundProperty,"LayerFillColorDefaultBrush");
        bodyBox.SetResourceReference(Border.BorderBrushProperty,"CardStrokeColorDefaultBrush");

        // the last button (No, or OK alone) is Enter's and Esc's; it, Esc and the close button answer no
        var last=new Button{Content=no,MinWidth=96,Height=32,Padding=new Thickness(12,0,12,0),IsDefault=true,IsCancel=true};
        last.SetResourceReference(StyleProperty,"AccentButtonStyle");
        AutomationProperties.SetAutomationId(last,yes!=null?"MessageNo":"MessageOk");
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(24,20,24,20)};
        if(yes!=null){
            var first=new Button{Content=yes,MinWidth=96,Height=32,Padding=new Thickness(12,0,12,0),Margin=new Thickness(0,0,8,0)};
            AutomationProperties.SetAutomationId(first,"MessageYes");
            first.Click+=delegate{DialogResult=true;};
            buttons.Children.Add(first);
        }
        buttons.Children.Add(last);
        var all=new DockPanel();DockPanel.SetDock(buttons,Dock.Bottom);all.Children.Add(buttons);all.Children.Add(bodyBox);
        Content=all;
        Loaded+=delegate{last.Focus();};
    }
    // a message with OK
    public static void Tell(Window owner,string title,string text){new MessageWindow(owner,title,text,null,T.Ok).ShowDialog();}
    // a question: true only when yes, its button named for what it does, is picked
    public static bool Ask(Window owner,string title,string text,string yes,string no){return new MessageWindow(owner,title,text,yes,no).ShowDialog()==true;}
}
}
