using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DogSC.Windows;

internal sealed class WindowPicker : Window
{
    public CaptureTarget? Target {get;private set;}
    public string? TargetName {get;private set;}

    public WindowPicker()
    {
        Title="选择要录制的窗口";
        FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");
        FontSize=13;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        ShowInTaskbar=false;
        Width=515; Height=440; MinWidth=395; MinHeight=280;
        Background=Brushes.White;
        var panel=new DockPanel { Margin=new Thickness(18) };
        var hint=new TextBlock
        {
            Text="只录制窗口客户区。录制期间保持窗口可见，不要最小化或改变尺寸。",
            TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,0,0,12),LineHeight=20
        };
        DockPanel.SetDock(hint,Dock.Top);
        panel.Children.Add(hint);
        var actions=new StackPanel
        {
            Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right, Margin=new Thickness(0,12,0,0)
        };
        actions.Children.Add(new Button{Content="取消", IsCancel=true, Margin=new Thickness(0,0,8,0)});
        var apply=new Button{Content="选择窗口", IsDefault=true,Style=(Style)FindResource("Primary")};
        actions.Children.Add(apply);
        DockPanel.SetDock(actions,Dock.Bottom);
        panel.Children.Add(actions);
        var choices=CaptureTarget.VisibleWindows();
        var list=new ListBox {ItemsSource=choices.Select(c=>$"{c.Target.Bounds.Width} × {c.Target.Bounds.Height}     {c.Title}").ToArray()};
        void Pick()
        {
            if (list.SelectedIndex<0) return;
            var item=choices[list.SelectedIndex];
            if (item.Target.CurrentBounds().IsEmpty) { hint.Text="这个窗口已不可见，请重新选择。";return; }
            Target=item.Target;
            TargetName=item.Title;
            DialogResult=true;
        }
        list.MouseDoubleClick+=(_,_)=>Pick();
        apply.Click+=(_,_)=>Pick();
        panel.Children.Add(list);
        Content=panel;
    }
}
