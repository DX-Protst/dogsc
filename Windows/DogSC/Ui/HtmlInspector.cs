using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static DogSC.Windows.StudioKit;

namespace DogSC.Windows;

public partial class MainWindow
{
    private MotionInfo? htmlInfo;
    private MotionSource? htmlDoc;
    private Element? htmlItem;
    private string activeNode="";
    private bool nodeTargeted;
    private double htmlTime;
    private CancellationTokenSource? htmlInspection;
    private MotionPatch? htmlDrag;
    private string? htmlError;
    private MotionNode? CurrentNode=>htmlInfo?.Nodes.FirstOrDefault(n=>n.Key==activeNode);
    private static MotionPatch PatchOf(Element e,string key)=>e.Html.Nodes.FirstOrDefault(p=>p.Key==key)??new(key);
    private void ChangeNode(Func<MotionPatch,MotionPatch> f,string? merge=null)
    {
        if(string.IsNullOrEmpty(activeNode))return;
        var id=activeNode;
        AdjustElement(e=>e with{Html=e.Html with{Nodes=[..e.Html.Nodes.Where(p=>p.Key!=id),f(PatchOf(e,id))]}},merge);
    }
    private void ChangeField(MotionField field,string value)
    {
        if(field.Type=="number"&&(!double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out var n)||!double.IsFinite(n)))
        {Notify("请填写数字。");return;}
        AdjustElement(e=>e with {Html=e.Html with {Fields=[..e.Html.Fields.Where(p=>p.Key!=field.Key),field with {Value=value}]}});
    }
    private async void InspectHtml(Element item,double time)
    {
        htmlInspection?.Cancel();
        using var request=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        htmlInspection=request;
        if(htmlItem?.File!=item.File){htmlDoc=null;htmlInfo=null;activeNode="";}
        htmlItem=item;htmlTime=time;htmlError=null;
        try
        {
            await Task.Delay(45,request.Token);
            var size=RenderPlan.Canvas(movie!);
            var doc=await MotionDocument.ReadAsync(item.File!,request.Token);
            var result=await MotionDocument.RenderAsync(item,time,Math.Min(1080,size.Width),
                RenderPlan.Even(size.Height*Math.Min(1080,size.Width)/(double)size.Width),true,request.Token);
            request.Token.ThrowIfCancellationRequested();
            if(result.Info?.Nodes==null||result.Info.Fields==null||result.Info.Nodes.Length>512||
                result.Info.Nodes.Any(n=>n==null||string.IsNullOrEmpty(n.Key)||n.Name==null||n.Color==null||n.Fill==null||
                n.Font==null||n.Box.W is <0 or >30||n.Box.H is <0 or >30||Math.Abs(n.Box.X)>100||Math.Abs(n.Box.Y)>100||
                !IsHex(n.Color)||n.Fill.Length!=0&&!IsHex(n.Fill))||
                result.Info.Fields.Any(f=>f==null||f.Key==null||f.Value==null||f.Type==null))
                throw new InvalidDataException("模板没有返回可编辑元素。");
            htmlDoc=doc;htmlInfo=result.Info;
            if(CurrentNode==null)activeNode=htmlInfo.Nodes.FirstOrDefault(n=>n.Text!=null)?.Key??
                htmlInfo.Nodes.LastOrDefault()?.Key??"";
        }
        catch(OperationCanceledException){return;}
        catch(Exception ex)when(!request.IsCancellationRequested){htmlError=ex.Message;}
        catch(Exception)when(request.IsCancellationRequested){return;}
        finally{if(htmlInspection==request)htmlInspection=null;}
        if(!request.IsCancellationRequested&&Selected==item&&pane==Pane.Element&&!adjusting&&!playing&&dragging==BoxTarget.None)
        {
            if(!InspectorBody.IsKeyboardFocusWithin||Keyboard.FocusedElement is not TextBox)RebuildInspector();
            DrawSelection();
        }
    }
    private static bool IsHex(string v)=>v.Length==6&&v.All(Uri.IsHexDigit);
    private void HtmlControls(Element item)
    {
        InspectorTitle.Text="动效";
        double time=Math.Clamp(position,item.Start,Math.Max(item.Start,item.End-.001));
        if(htmlItem!=item||Math.Abs(htmlTime-time)>.005)InspectHtml(item,time);
        var source=Sky.Label(Path.GetFileName(item.File!),12,"Muted",true);source.ToolTip=item.File;Append(source.Space(0,1,0,7));
        TitleLine("布局");
        var b=item.Bounds;
        var anchors=Tiles(3,Enumerable.Range(0,9).Select(i=>
        {
            var button=Sky.Button("对齐",()=>AdjustElement(e=>e with {Bounds=e.Bounds.CenterAt(
                new[]{e.Bounds.W/2,.5,1-e.Bounds.W/2}[i%3],new[]{e.Bounds.H/2,.5,1-e.Bounds.H/2}[i/3])}),"Bare");
            button.Width=21;button.Height=17;button.Padding=new(0);
            button.Content=new System.Windows.Shapes.Ellipse{Height=i==4?6:4,Width=i==4?6:4,Fill=Sky.Ink(i==4?"Accent":"Mark")};
            return button;
        }));
        var group=Sky.Row(new Border{CornerRadius=new(7),Child=anchors}.Paint("Well"));
        foreach(bool horizontal in new[]{true,false})
        {
            var field=StudioKit.Input($"{(horizontal?b.CenterX:b.CenterY)*100:0.##}%",text=>
            {
                if(!double.TryParse(text.TrimEnd('%'),out var p)||!double.IsFinite(p))return;
                double v=Math.Clamp(p/100,-1,2);
                AdjustElement(e=>e with{Bounds=e.Bounds.CenterAt(horizontal?v:e.Bounds.CenterX,horizontal?e.Bounds.CenterY:v)});
            });
            field.Width=54;group.Children.Add(Sky.Label(horizontal?"X":"Y",12,"Muted").Space(7,0,3));group.Children.Add(field);
        }
        Append(Sky.Pair(Sky.Label("位置",12,"Muted",true),group,53));
        Percent("大小",b.W,1,v=>ResizeItem(v,true),.03,3);
        Append(Sky.Button("恢复模板布局与时长",()=>AdjustElement(e=>e with {Bounds=UnitRect.Full,
            End=Math.Min(movie!.Length,e.Start+(htmlDoc?.Seconds??3)),SourceIn=0,Speed=1,Opacity=1,Rotation=0}),"Bare").Tone("Muted"));
        Rule();TitleLine("外观");
        Percent("不透明度",item.Opacity,1,v=>AdjustElement(e=>e with {Opacity=v},"htmlOpacity"));
        if(item.AttachedSound!=null||htmlDoc?.Sound!=null)
        {
            Rule();TitleLine("动效声音");
            Check("播放声音",!item.Muted,v=>AdjustElement(e=>e with{Muted=!v}));
            Percent("音量",item.MotionGain??MotionFoley.Gain,MotionFoley.Gain,
                v=>AdjustElement(e=>e with{MotionGain=v},"htmlGain"));
        }
        if(htmlError!=null){Help(htmlError);ActionButton("refresh","重新载入",()=>{htmlItem=null;RebuildInspector();});}
        if(htmlInfo==null&&htmlError==null)Help("正在读取动效元素…");
        if(htmlInfo is { } info)
        {
            if(info.Nodes.Length>0)
            {
                Rule();TitleLine("画面元素");
                var list=new ComboBox{ItemsSource=info.Nodes.Select(n=>n.Name).ToArray(),SelectedIndex=Array.FindIndex(info.Nodes,n=>n.Key==activeNode)};
                list.SelectionChanged+=(_,_)=>{if(list.IsLoaded&&list.SelectedIndex>=0){nodeTargeted=true;activeNode=info.Nodes[list.SelectedIndex].Key;RebuildInspector();DrawSelection();}};
                Append(list.Space(0,4,0,5));
                if(CurrentNode is {} node)
                {
                    var change=PatchOf(item,node.Key);
                    if(node.Text!=null)
                    {
                        TitleLine("文字");
                        Append(StudioKit.Input(change.Text??node.Text,t=>ChangeNode(n=>n with {Text=t}),limit:8192).Space(0,2,0,8));
                        Append(Swatch("文字颜色",change.Color??node.Color,c=>ChangeNode(n=>n with {Color=c})));
                        FontControl(change.Font??node.Font,change.Bold??node.Bold,
                            f=>ChangeNode(n=>n with {Font=f}),v=>ChangeNode(n=>n with {Bold=v}));
                    }
                    string fill=change.Fill??node.Fill;
                    if(fill.Length!=0)
                    {
                        Append(Swatch("填充颜色",fill,c=>ChangeNode(n=>n with{Fill=c})));
                        Append(Sky.Button("清除填充",()=>ChangeNode(n=>n with{Fill=""}),"Bare"));
                    }
                    else Append(Sky.Pair(Sky.Label("填充颜色",13,"Muted",true),Sky.Button("＋ 无填充",()=>ChangeNode(n=>n with{Fill="FFFFFF"}),"Tool")));
                    if(node.Key!="background")
                    {
                        Percent("大小",change.Size,1,v=>ChangeNode(n=>n with {Size=v},"htmlSize"),.05,5);
                        Percent("水平偏移",change.X,0,v=>ChangeNode(n=>n with {X=v},"htmlX"),-2,2);
                        Percent("垂直偏移",change.Y,0,v=>ChangeNode(n=>n with {Y=v},"htmlY"),-2,2);
                        Value("旋转",change.Angle,-180,180,0,v=>ChangeNode(n=>n with {Angle=v},"htmlAngle"),"°");
                        Percent("不透明度",change.Opacity,1,v=>ChangeNode(n=>n with{Opacity=v},"htmlAlpha"));
                        Check("显示元素",!change.Hidden,v=>ChangeNode(n=>n with {Hidden=!v}));
                    }
                    ActionButton("refresh","还原此元素",()=>AdjustElement(e=>e with {Html=e.Html with{Nodes=e.Html.Nodes.Where(p=>p.Key!=node.Key).ToArray()}}));
                }
            }
            if(info.Fields.Length>0)
            {
                Rule();TitleLine("模板参数");
                foreach(var field in info.Fields)
                {
                    if(field.Value.StartsWith('#')&&IsHex(field.Value[1..]))
                        Append(Swatch(field.Key,field.Value[1..],v=>ChangeField(field,"#"+v)));
                    else if(field.Type=="boolean")Check(field.Key,field.Value=="true",v=>ChangeField(field,v?"true":"false"));
                    else {TitleLine(field.Key);Append(StudioKit.Input(field.Value,v=>ChangeField(field,v),limit:8192));}
                }
            }
        }
        if(htmlDoc is {Script:true} doc)
        {
            Rule();
            Check("本次运行允许模板脚本",MotionDocument.Allowed(doc),on=>
            {
                if(on&&MessageBox.Show(this,"仅对你信任的 HTML 使用。此文件中的脚本将在独立的 WebView2 页面运行，以实现逐帧动效。允许此文件在本次启动期间运行？",
                    "DogSC",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes){RebuildInspector();return;}
                MotionDocument.Allow(doc,on);htmlItem=null;Previews.Attach(movie!,projectPath,true);
                ClearComposite();ClearMonitor();RebuildInspector();UpdateHead();
            },"CSS 动画无需开启。脚本只用于可信模板的参数和时间定位。");
        }
        TimingControls();
        ActionButton("play","预览动效",()=>{Pause();Seek(item.Start);auditionEnd=item.End;StartPlayback();});
    }
    private void DrawHtmlNode(Rect outer)
    {
        if(!nodeTargeted||CurrentNode is not {} n||n.Key=="background"||n.Hidden||n.Box.W<=0||n.Box.H<=0)return;
        var box=n.Box;double x=outer.X+box.X*outer.Width,y=outer.Y+box.Y*outer.Height;
        if(dragging==BoxTarget.HtmlNode&&htmlDrag!=null&&Selected is {} draggingItem)
        {
            var current=PatchOf(draggingItem,n.Key);
            x+=(current.X-htmlDrag.X)*outer.Width;y+=(current.Y-htmlDrag.Y)*outer.Height;
        }
        var border=new Border{Width=Math.Max(1,box.W*outer.Width),Height=Math.Max(1,box.H*outer.Height),CornerRadius=new(4),
            BorderThickness=new(1.5),BorderBrush=Sky.Ink("Accent"),IsHitTestVisible=false};
        Canvas.SetLeft(border,x);Canvas.SetTop(border,y);Adorners.Children.Add(border);
        if(dragging!=BoxTarget.None)return;
        var badge=new Border{CornerRadius=new(4),Padding=new(5,1,5,1),Child=Sky.Label(n.Name,10,"Inverse",true),
            IsHitTestVisible=false,MaxWidth=148}.Paint("Accent");
        Canvas.SetLeft(badge,x);Canvas.SetTop(badge,Math.Max(0,y-21));Adorners.Children.Add(badge);
        var row=Sky.Row();
        if(n.Text!=null)
        {
            row.Children.Add(Sky.Icon("pencil","编辑文字",EditHtmlText,14,26));
            row.Children.Add(Sky.Icon("bold","粗体",()=>ChangeNode(p=>p with {Bold=!(p.Bold??n.Bold)}),15,26));
            row.Children.Add(Sky.Button("字体",()=>Inspect(Pane.Element),"Bare"));
            var swatch=Swatch("颜色",n.Color,c=>ChangeNode(p=>p with {Color=c}));
            swatch.Content=new Border{Width=15,Height=15,CornerRadius=new(4),Background=Hex(n.Color)};
            swatch.Width=swatch.Height=27;row.Children.Add(swatch);
        }
        row.Children.Add(Sky.Icon("eye","隐藏",()=>ChangeNode(p=>p with{Hidden=true}),15,26));
        var tools=new Border{CornerRadius=new(10),Child=row,Padding=new(5,2,5,2),Effect=Sky.Shadow(10,3,.15)}.Paint("Tools");
        Canvas.SetLeft(tools,Math.Clamp(x,0,Math.Max(0,previewWidth-174)));Canvas.SetTop(tools,Math.Max(0,y-57));
        Adorners.Children.Add(tools);
    }
    private void EditHtmlText()
    {
        if(CurrentNode?.Text is {} text)Prompt(InspectorTitle,"编辑文字",text,v=>ChangeNode(p=>p with{Text=v}),limit:8192);
    }
    private bool BeginHtmlDrag(Point p,int count)
    {
        if(htmlInfo==null||Selected is not {} item||htmlItem?.File!=item.File)return false;
        var b=item.Bounds;
        var n=htmlInfo.Nodes.LastOrDefault(n=>n.Key!="background"&&!n.Hidden&&n.Box.Contains((p.X-b.X)/b.W,(p.Y-b.Y)/b.H));
        if(n==null)return false;
        nodeTargeted=true;activeNode=n.Key;RebuildInspector();DrawSelection();
        if(count==2&&n.Text!=null){EditHtmlText();return true;}
        htmlDrag=PatchOf(item,activeNode);dragging=BoxTarget.HtmlNode;dragOrigin=p;dragBounds=b;grip=-1;
        Adorners.CaptureMouse();return true;
    }
    private void DragHtmlNode(Vector delta)
    {
        if(htmlDrag==null)return;
        ChangeNode(n=>n with {X=Math.Clamp(htmlDrag.X+delta.X/dragBounds.W,-4,4),
            Y=Math.Clamp(htmlDrag.Y+delta.Y/dragBounds.H,-4,4)},"htmlMove");
    }
    private bool HtmlKey(KeyEventArgs e)
    {
        if(!nodeTargeted||Selected?.Kind!=ElementKind.Html||CurrentNode is not {} n||n.Key=="background"||n.Hidden||
            Keyboard.Modifiers is not (ModifierKeys.None or ModifierKeys.Shift))return false;
        double step=Keyboard.Modifiers==ModifierKeys.Shift?10:1;
        if(e.Key==Key.Delete)ChangeNode(p=>p with{Hidden=true});
        else if(e.Key==Key.Enter&&n.Text!=null)EditHtmlText();
        else if(e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            var size=RenderPlan.Canvas(movie!);
            ChangeNode(p=>p with{X=Math.Clamp(p.X+step/size.Width*(e.Key==Key.Left?-1:e.Key==Key.Right?1:0),-4,4),
                Y=Math.Clamp(p.Y+step/size.Height*(e.Key==Key.Up?-1:e.Key==Key.Down?1:0),-4,4)},"htmlArrows");
            InspectHtml(Selected!,position);
        }
        else return false;
        e.Handled=true;return true;
    }
}
