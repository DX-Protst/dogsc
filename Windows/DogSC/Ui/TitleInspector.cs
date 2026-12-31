using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static DogSC.Windows.StudioKit;

namespace DogSC.Windows;

public partial class MainWindow
{
    private Action? editCurrentTitle;
    private bool textDetails,titleCollapsed;
    private double CanvasAspect
    {
        get
        {
            if(movie==null)return 16d/9;
            var (w,h)=RenderPlan.Canvas(movie);
            return w/(double)h;
        }
    }

    internal Element TitleItem(int index,double? start=null,double? end=null,string? text=null)
    {
        double length=movie?.Length??5;
        double a=start??Math.Min(position,Math.Max(0,length-.25)),last=end??Math.Min(length,a+3);
        var title=TitlePlate.Commit(TitlePlate.Template((Heading)index,text??TitlePlate.Samples[index]));
        double w=index==2?.34:.43;
        var bounds=TitlePlate.Fit(title,new UnitRect(.5-w/2,.4,w,.2),CanvasAspect);
        return new(ElementKind.Title,a,last,bounds)
        {
            Title=title,Transition=new(Animation.Fade,Animation.Fade,Math.Min(.21,(last-a)/4),Math.Min(.16,(last-a)/4),AutoExit:true),
            Width=0,Radius=0,Shadow=.34
        };
    }

    private void BeginTitleEdit()
    {
        if(Selected?.Kind!=ElementKind.Title)return;
        if(titleCollapsed){titleCollapsed=false;RebuildInspector();}
        editCurrentTitle?.Invoke();
    }

    internal void ChangeTitle(string? text=null,Heading? template=null,string? color=null)
    {
        if(Selected is not {Kind:ElementKind.Title} item||movie==null)return;
        var t=item.Title;
        try
        {
            string value=text==null?t.Text:TitlePlate.Normalize(text);
            var style=template!=null?TitlePlate.Template(template.Value,value,color??t.Color) with {Shadow=t.Shadow}:
                t.Editable with{Text=value,Color=color??t.Color};
            if(style==t.Editable&&(t.Fitted||template==null))return;
            if(t.Fitted||template!=null)style=TitlePlate.Commit(style);
            var box=style.Fitted&&item.LockAspect?TitlePlate.Fit(style,item.Bounds,CanvasAspect):item.Bounds;
            AdjustElement(element=>element with {Title=style,Bounds=box});
        }
        catch(InvalidDataException e){Notify(e.Message);RebuildInspector();}
    }

    private void TitleInspector(Element item)
    {
        var t=item.Title;
        var section=Sky.Button("标题",()=>{titleCollapsed=!titleCollapsed;RebuildInspector();},"Bare");
        section.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        section.Content=Sky.Pair(Sky.Row(new Symbol("text",17),Sky.Label("标题",13,"Ink",true).Space(7)),
            new Symbol(titleCollapsed?"chevron":"chevronDown",14,"Muted"),32);
        section.Height=34;Append(section.Space(0,0,0,4));
        if(!titleCollapsed)
        {
            var row=new Grid{Height=32};
            var key=Sky.Button("修改标题",BeginTitleEdit,"Bare").Paint("Well");
            key.Height=32;key.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            key.Content=Sky.Pair(Sky.Label(t.Text,12,"Ink",true).Space(9,0,5),
                new Symbol("pencil",14,"Muted").Space(0,0,9),30);
            key.ToolTip="修改标题";
            row.Children.Add(key);
            Append(row);
            editCurrentTitle=()=>
            {
                if(!row.IsLoaded||row.Children.Count!=1||Selected!=item)return;
                var field=new TextBox{Height=32,Text=t.Text,MaxLength=1024,VerticalContentAlignment=VerticalAlignment.Center};
                AutomationProperties.SetName(field,"标题文字");
                row.Children.Add(field);
                key.Visibility=Visibility.Collapsed;
                bool finished=false;
                void End(bool commit)
                {
                    if(finished)return;
                    finished=true;
                    key.Visibility=Visibility.Visible;row.Children.Remove(field);
                    if(commit&&Selected==item)ChangeTitle(text:field.Text);
                }
                field.PreviewKeyDown+=(_,e)=>
                {
                    if(e.Key is not (Key.Enter or Key.Escape))return;
                    e.Handled=true;End(e.Key==Key.Enter);
                };
                field.LostKeyboardFocus+=(_,_)=>End(true);
                field.BringIntoView();field.Focus();field.SelectAll();
            };
            Append(Sky.Segments(TitlePlate.Names,(int)t.Template,i=>ChangeTitle(template:(Heading)i),30).Space(0,8,0,4));
            Append(Swatch("文字颜色",t.Color,x=>ChangeTitle(color:x)));
        }
        Append(Sky.LinkRow("更多文字设置",textDetails?"收起":"展开","text",()=>{textDetails=!textDetails;RebuildInspector();},29));
        if(textDetails)
        {
            AdvancedText(t);
        }
        else
        {
            Rule();TitleLine("外观");
            Percent("阴影",t.Shadow,.34,x=>AdjustElement(a=>a with{Title=a.Title with{Shadow=x}},"titleShade"));
        }
    }
}
