using System.Globalization;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    const int MinZoom=50,MaxZoom=180,ZoomStep=5;
    TrackBar? zoomSlider;
    bool updatingZoom;
    Label? zoomValue;
    sealed class CompactZoomSlider : TrackBar
    {
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if(e is HandledMouseEventArgs handled)handled.Handled=true;
        }
    }
    string ZoomPath=>Path.Combine(root,"ui-zoom.txt");
    static int NormalizeZoom(int value)=>Math.Clamp((int)(Math.Round(Math.Clamp(value,MinZoom,MaxZoom)/(double)ZoomStep)*ZoomStep),MinZoom,MaxZoom);
    void LoadZoom()
    {
        int value=100;
        try{if(File.Exists(ZoomPath)&&int.TryParse(File.ReadAllText(ZoomPath),out int saved))value=NormalizeZoom(saved);}
        catch(IOException){}catch(UnauthorizedAccessException){}
        ApplyZoom(value);
    }
    void ChangeZoom(int requested)
    {
        var value=NormalizeZoom(requested);
        if(value!=uiZoom)ApplyZoom(value);
        RefreshZoomControls();
        if(!testMode)
        {
            try{AtomicText(ZoomPath,value.ToString(CultureInfo.InvariantCulture));}
            catch(Exception ex){state.Text="Veľkosť sa zmenila, uloženie nastavenia zlyhalo: "+ex.Message;}
        }
    }
    void RefreshZoomControls()
    {
        updatingZoom=true;
        try{
            if(zoomSlider is {IsDisposed:false} slider && slider.Value!=uiZoom)slider.Value=uiZoom;
            if(zoomValue is {IsDisposed:false} label)label.Text=uiZoom+" %";
        }finally{updatingZoom=false;}
    }
    void AddZoomSettings(TableLayoutPanel stack)
    {
        Put(stack,Heading("Vzhľad aplikácie"));
        var row=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true};
        zoomValue=new Label{Text=uiZoom+" %",AutoSize=true,Tag="metric",Margin=new Padding(8,5,8,5)};
        row.Controls.Add(zoomValue);
        row.Controls.Add(ActionButton("− 5 %",()=>{ChangeZoom(uiZoom-5);return Task.CompletedTask;}));
        row.Controls.Add(ActionButton("+ 5 %",()=>{ChangeZoom(uiZoom+5);return Task.CompletedTask;}));
        row.Controls.Add(ActionButton("Predvolené 100 %",()=>{ChangeZoom(100);return Task.CompletedTask;}));
        Put(stack,row);
        var sliderRow=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false};
        zoomSlider=new CompactZoomSlider{Minimum=MinZoom,Maximum=MaxZoom,Value=uiZoom,TickFrequency=10,SmallChange=ZoomStep,LargeChange=10,AutoSize=true,Width=320,AccessibleName="Veľkosť rozhrania v percentách"};
        zoomSlider.ValueChanged+=(s,e)=>{if(!updatingZoom&&zoomSlider!=null)ChangeZoom(zoomSlider.Value);};
        sliderRow.Controls.Add(zoomSlider);
        Put(stack,sliderRow);
        Put(stack,Note("50 % — kompaktné    |    100 % — štandard    |    180 % — veľké. Skratky Ctrl + plus / mínus, Ctrl + 0 na obnovenie fungujú aj na ostatných stránkach."));
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
    {
        if(!busy)
        {
            if(keyData is (Keys.Control|Keys.Add) or (Keys.Control|Keys.Oemplus)){ChangeZoom(uiZoom+5);return true;}
            if(keyData is (Keys.Control|Keys.Subtract) or (Keys.Control|Keys.OemMinus)){ChangeZoom(uiZoom-5);return true;}
            if(keyData is (Keys.Control|Keys.D0) or (Keys.Control|Keys.NumPad0)){ChangeZoom(100);return true;}
        }
        return base.ProcessCmdKey(ref msg,keyData);
    }
    void VerifyLiveZoom()
    {
        if(NormalizeZoom(0)!=50||NormalizeZoom(200)!=180||NormalizeZoom(103)!=105)throw new InvalidOperationException("Zoom range regression.");
        Navigate("Nastavenia");
        if(zoomSlider==null||zoomValue==null)throw new InvalidOperationException("Live zoom controls missing.");
        foreach(int value in new[]{50,100,180,100})
        {
            zoomSlider.Value=value;
            Application.DoEvents();
            if(uiZoom!=value||zoomValue.Text!=value+" %"||Math.Abs(BodyPoints(value)-11f*value/100f)>0.01f)
                throw new InvalidOperationException("Live zoom not applied.");
        }
    }
}
