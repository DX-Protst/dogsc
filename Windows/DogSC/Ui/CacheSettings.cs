using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DogSC.Windows;

internal sealed partial class SettingsWindow
{
    private FrameworkElement CacheSettings()
    {
        var project=host.CurrentProjectFile;
        var used=Sky.Hint("所有项目共用");
        var limit=Sky.Hint("");
        var choices=Sky.Row();
        var owner=Sky.Column(Sky.Label("缓存上限",13,"Body",true),limit.Space(0,2));
        var breakdown=Sky.Column(Sky.Label("缓存占用",13,"Body",true),used.Space(0,2));
        var clear=Sky.Button(project==null?"清空缓存":"清理其他项目",()=>{},"Tool");
        clear.IsEnabled=false;
        var body=Sky.Column(Sky.Pair(owner,choices,54),Sky.Pair(breakdown,clear,54));
        RenderStorage.Stats? usage=null;
        bool editing=false;
        void Update()
        {
            var text=P.CacheLimitGB==0?"自动上限 32 GB":"所有项目共用";
            limit.Text=usage==null?text:text+" · 磁盘可用 "+ExportCache.Size(usage.Free);
            clear.IsEnabled=usage?.Other>0&&!editing;
        }
        async void Refresh(bool remove)
        {
            if(host.CurrentProjectFile!=project)return;
            clear.IsEnabled=false;
            try
            {
                usage=await Task.Run(()=>
                {
                    if(remove)RenderStorage.ClearOthers(project);
                    return RenderStorage.Usage(project);
                });
                used.Text=project==null?"所有项目共用，已用 "+ExportCache.Size(usage.Other):
                    $"当前项目 {ExportCache.Size(usage.Current)} · 其他项目 {ExportCache.Size(usage.Other)}";
                Update();
            }
            catch(Exception){used.Text="暂时无法管理缓存";}
        }
        async void Apply(int gb)
        {
            if(host.CurrentProjectFile!=project)return;
            long next=(gb==0?32:gb)*RenderStorage.GB;
            if(project!=null&&next<RenderStorage.Limit&&(usage==null||next<usage.Current)&&
                MessageBox.Show(this,"当前项目的部分缓存可能被清理，下次需要重新渲染。项目和素材会保留。","调低缓存上限？",
                    MessageBoxButton.OKCancel,MessageBoxImage.Warning,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
            P.CacheLimitGB=RenderStorage.LimitGB=gb;P.Save();Choose();
            try{await Task.Run(()=>RenderStorage.Reserve(0));}
            catch(Exception ex){used.Text=ex.Message;}
            host.CacheChanged();Refresh(false);
        }
        void Custom()
        {
            choices.Children.Clear();
            editing=true;Update();
            var box=new TextBox{Text=(P.CacheLimitGB>0?P.CacheLimitGB:32).ToString(),Width=60,Height=28,
                TextAlignment=TextAlignment.Right,MaxLength=5,VerticalContentAlignment=VerticalAlignment.Center};
            var apply=Sky.Button("应用",()=>{if(int.TryParse(box.Text,out int n)&&n is >=1 and <=65536)Apply(n);},"Primary");
            var cancel=Sky.Button("取消",Choose);
            cancel.Height=apply.Height=28;
            cancel.Padding=apply.Padding=new(8,0,8,0);
            box.TextChanged+=(_,_)=>{
                apply.IsEnabled=int.TryParse(box.Text,out int n)&&n is >=1 and <=65536;
                if(!apply.IsEnabled)limit.Text="请输入 1 至 65536 的整数";else Update();
            };
            box.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter&&apply.IsEnabled){Apply(int.Parse(box.Text));e.Handled=true;}};
            choices.Children.Add(Sky.Row(box,Sky.Label("GB").Space(4),cancel.Space(4,0,5),apply));
            box.Focus();box.SelectAll();
        }
        static string Title(int n)=>n==0?"自动":$"{n} GB";
        void Choose()
        {
            choices.Children.Clear();editing=false;Update();
            var menu=new ContextMenu{FontFamily=Sky.Family,FontSize=13};
            foreach(int gb in RenderStorage.Presets)
            {
                var item=new MenuItem{Header=Title(gb),IsChecked=P.CacheLimitGB==gb};
                item.Click+=(_,_)=>Apply(gb);menu.Items.Add(item);
            }
            var custom=new MenuItem{Header="自定义…"};
            custom.Click+=(_,_)=>Custom();menu.Items.Add(new Separator());menu.Items.Add(custom);
            var show=Sky.Button(Title(P.CacheLimitGB),()=>menu.IsOpen=true,"Tool","chevronDown",12);
            show.Height=30;
            show.ToolTip="仅限制已保存的缓存，不预占磁盘空间。降低上限会优先清理较久未用的缓存。";
            menu.PlacementTarget=show;choices.Children.Add(show);
        }
        clear.Click+=(_,_)=>Refresh(true);
        Choose();Refresh(false);return body;
    }
}
