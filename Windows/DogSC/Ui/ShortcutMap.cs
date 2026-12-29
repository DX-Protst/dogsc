using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DogSC.Windows;

internal enum EditCommand
{
    Split,Marker,Remove,TrimBefore,TrimAfter,Select,Blade,Hand,Snap,Fit,
    Play,Focus,PreviousFrame,NextFrame,BackFive,ForwardFive,PreviousCut,NextCut,
    Duplicate,Copy,Cut,Paste,PasteAttributes,ExportSelection
}
internal readonly record struct Shortcut(Key Key,ModifierKeys Mods=ModifierKeys.None)
{
    public static Shortcut Read(KeyEventArgs e)=>new(e.Key switch
    {Key.System=>e.SystemKey,Key.ImeProcessed=>e.ImeProcessedKey,_=>e.Key},Keyboard.Modifiers);
    public bool IsModifier=>Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;
    public string Text
    {
        get
        {
            if(Key==Key.None)return "未设置";
            string label=Key switch
            {
                Key.Left=>"←",Key.Right=>"→",Key.Down=>"↓",Key.Up=>"↑",Key.Space=>"空格",Key.OemQuestion=>"/",
                Key.OemComma=>",",Key.OemPeriod=>".",Key.OemPlus=>"=",Key.OemMinus=>"-",Key.OemSemicolon=>";",
                >=Key.D0 and <=Key.D9=>((int)Key-(int)Key.D0).ToString(),_=>Key.ToString()
            };
            return (Mods.HasFlag(ModifierKeys.Control)?"Ctrl + ":"")+(Mods.HasFlag(ModifierKeys.Alt)?"Alt + ":"")+
                (Mods.HasFlag(ModifierKeys.Shift)?"Shift + ":"")+label;
        }
    }
}
internal static class ShortcutMap
{
    private const ModifierKeys C=ModifierKeys.Control,S=ModifierKeys.Shift,A=ModifierKeys.Alt;
    public static readonly (string Label,Shortcut Default)[] Commands=[
        ("在播放头切开片段",new(Key.S)),("在播放头添加或移除录制标记",new(Key.None)),("删除当前选中项",new(Key.D)),
        ("向前修剪，移除播放头前的部分",new(Key.Q)),("向后修剪，移除播放头后的部分",new(Key.W)),
        ("选择工具",new(Key.A)),("切割工具",new(Key.B)),("平移时间线",new(Key.H)),
        ("开启或关闭吸附",new(Key.N)),("显示完整时间线",new(Key.F)),
        ("播放 / 暂停",new(Key.Space)),("专注预览，按 Esc 返回",new(Key.F,C|S)),
        ("后退 1 帧",new(Key.Left)),("前进 1 帧",new(Key.Right)),("后退 5 帧",new(Key.Left,S)),
        ("前进 5 帧",new(Key.Right,S)),("上一个剪辑点",new(Key.Up)),("下一个剪辑点",new(Key.Down)),
        ("在所选片段后制作副本",new(Key.D,C)),("复制所选片段",new(Key.C,C)),("剪切所选片段",new(Key.X,C)),
        ("在指针或播放头位置粘贴片段",new(Key.V,C)),("粘贴属性，保留同类片段的时间和素材",new(Key.V,C|A)),
        ("导出选中的主片段范围",new(Key.X,A))];
    public static readonly (string Label,Shortcut Key)[] Fixed=[
        ("撤销",new(Key.Z,C)),("重做",new(Key.Z,C|S)),("重做",new(Key.Y,C)),("显示或隐藏左栏",new(Key.L,C|A)),
        ("扩大监视器",new(Key.Tab)),("搜索素材",new(Key.F,C)),("打开项目",new(Key.O,C)),
        ("导入素材",new(Key.I,C)),("导入录屏项目",new(Key.I,C|A)),("保存项目",new(Key.S,C)),
        ("另存为",new(Key.S,C|S)),("导出",new(Key.E,C)),("唤出助手",new(Key.K,C)),("快捷键",new(Key.OemQuestion,C)),
        ("体验设置",new(Key.OemComma,C)),("使用引导",new(Key.D0,C)),("开头",new(Key.Home)),("结尾",new(Key.End))];
    public static Shortcut Get(Preferences p,EditCommand action)=>p.KeysForEdit.GetValueOrDefault(action.ToString(),Commands[(int)action].Default);
    public static string Display(Preferences p,EditCommand action)
    {
        var binding=Get(p,action);
        if(action==EditCommand.Remove&&binding.Key!=Key.Delete&&Match(p,new(Key.Delete))==action)
            return binding.Key==Key.None?"Delete":binding.Text+" / Delete";
        return binding.Text;
    }
    public static EditCommand? Match(Preferences p,Shortcut key)
    {
        if(key.Key==Key.None)return null;
        foreach(var action in Enum.GetValues<EditCommand>())if(Get(p,action)==key)return action;
        if(key==new Shortcut(Key.Delete))return EditCommand.Remove;
        if(key==new Shortcut(Key.V,S|C))return EditCommand.PasteAttributes;
        return null;
    }
    public static string? Assign(Preferences p,EditCommand command,Shortcut key)
    {
        if(key.Key!=Key.None)
        {
            if(!Enum.IsDefined(key.Key)||key.IsModifier||key.Key is Key.Escape or Key.System or Key.ImeProcessed or Key.DeadCharProcessed||
                (key.Mods&~(C|S|A))!=0||key==new Shortcut(Key.F4,A))
                return "这个按键由系统保留，请换一个组合。";
            foreach(var pair in Fixed)if(pair.Key==key)return "已分配给「"+pair.Label+"」。";
            foreach(var other in Enum.GetValues<EditCommand>())if(command!=other&&Get(p,other)==key)
                return "已分配给「"+Commands[(int)other].Label+"」。";
        }
        if(Commands[(int)command].Default==key)p.KeysForEdit.Remove(command.ToString());
        else p.KeysForEdit[command.ToString()]=key;
        return null;
    }
}

internal sealed partial class SettingsWindow
{
    private EditCommand? editingKey;
    private Button? waitingKey;
    private TextBlock? shortcutNote;
    private void ShortcutPage()
    {
        var input=new TextBox{Height=31,Padding=new Thickness(7,4,5,4),ToolTip="搜索快捷键或操作",Background=System.Windows.Media.Brushes.Transparent,
            BorderThickness=new Thickness(0)};
        var hint=Sky.Label("搜索快捷键或操作",13,"Muted").Space(8);hint.IsHitTestVisible=false;
        var line=new Grid{Children={input,hint}};
        var search=new DockPanel();
        search.Children.Add(new Symbol("search",16,"Muted").Space(10));search.Children.Add(line);
        panel.Children.Add(new Border{Child=search,CornerRadius=new(9)}.Paint("Well").Space(0,5,0,6));
        shortcutNote=Sky.Hint("点按键位即可更改。按 Esc 取消，Backspace 清除。",11);
        panel.Children.Add(shortcutNote.Space(0,2,0,5));
        var results=Sky.Column();panel.Children.Add(results);
        void Render()
        {
            editingKey=null;waitingKey=null;
            results.Children.Clear();
            string query=input.Text.Trim();
            hint.Visibility=query.Length==0?Visibility.Visible:Visibility.Hidden;
            bool Contains(string value)=>value.Replace(" ","").Contains(query.Replace(" ",""),StringComparison.OrdinalIgnoreCase);
            void Section(string title,string icon)=>
                results.Children.Add(Sky.Row(new Symbol(icon,16,"Body").Space(0,0,8),Sky.Label(title,13,"Ink",true)).Space(0,10,0,7));
            void List(string title,string symbol,int first,int end)
            {
                bool any=false;
                for(int i=first;i<end;i++)
                {
                    var action=(EditCommand)i;
                    var name=ShortcutMap.Commands[i].Label;
                    var key=ShortcutMap.Display(P,action);
                    if(!Contains(name)&&!Contains(key))continue;
                    if(!any){Section(title,symbol);any=true;}
                    var change=Sky.Button(key,()=>{},"ButtonBaseStyle");
                    change.Padding=new Thickness(8,0,8,0);change.Height=23;
                    change.FontFamily=new System.Windows.Media.FontFamily("Consolas, Microsoft YaHei UI");change.FontSize=12;
                    change.Click+=(_,_)=>{
                        if(waitingKey!=null)EndAssignment();
                        editingKey=action;waitingKey=change;change.Content="按下新快捷键…";change.Paint("Wash").Tone("Accent");
                        shortcutNote.Text="按 Esc 取消。Backspace 清除当前键位。";shortcutNote.Tone("Muted");
                        change.Focus();
                    };
                    change.LostKeyboardFocus+=(_,_)=>{if(waitingKey==change)EndAssignment();};
                    var description=Sky.Label(name,12.5,"Body");description.ToolTip=name;
                    results.Children.Add(Sky.Pair(description.Space(0,0,8),change,34));
                }
            }
            List("剪辑","scissors",0,10);List("播放与查看","play",10,18);
            List("片段与选区","duplicate",18,ShortcutMap.Commands.Length);
            bool shown=false;
            foreach(var (name,key) in ShortcutMap.Fixed)
            {
                if(!Contains(name)&&!Contains(key.Text))continue;
                if(!shown){Section("项目与工作区","projects");shown=true;}
                results.Children.Add(Sky.Pair(Sky.Label(name,12.5,"Body"),Sky.Label(key.Text,12,"Muted"),32));
            }
            if(results.Children.Count==0)results.Children.Add(Sky.Hint("找不到匹配的操作。").Space(0,17));
            results.Children.Add(Sky.Rule(11));
            results.Children.Add(Sky.Button("恢复默认快捷键",()=>{P.KeysForEdit.Clear();P.Save();Render();shortcutNote.Text="已恢复默认快捷键。";},"Soft","refresh"));
        }
        input.TextChanged+=(_,_)=>Render();Render();
    }
    private void EndAssignment()
    {
        if(editingKey is {} action&&waitingKey is {} button)
        {button.Content=ShortcutMap.Display(P,action);button.Paint("Well").Tone("Ink");}
        editingKey=null;waitingKey=null;
    }
    private bool AssignShortcut(KeyEventArgs e)
    {
        if(section!=3||editingKey is not {} action)return false;
        e.Handled=true;
        var key=Shortcut.Read(e);
        if(key.IsModifier||e.IsRepeat)return true;
        if(key.Key==Key.Escape){EndAssignment();shortcutNote!.Text="已取消。";return true;}
        if(key.Key==Key.Back&&key.Mods==ModifierKeys.None)key=default;
        var error=ShortcutMap.Assign(P,action,key);
        shortcutNote!.Text=error??"已更新「"+ShortcutMap.Commands[(int)action].Label+"」。";
        shortcutNote.Tone(error==null?"Muted":"Signal");
        if(error==null){EndAssignment();P.Save();}
        return true;
    }
}
