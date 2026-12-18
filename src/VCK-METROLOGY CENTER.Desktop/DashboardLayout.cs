using System.Text.Json;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    sealed record DashboardLayoutOptions(int Scale=80,bool TechnicalDetails=false);
    DashboardLayoutOptions? dashboardLayout;
    string DashboardLayoutPath=>Path.Combine(root,"dashboard-layout-"+HashBytes(System.Text.Encoding.UTF8.GetBytes(currentUser.Name.Trim().ToUpperInvariant()))+".json");
    DashboardLayoutOptions DashboardLayout
    {
        get{
            if(dashboardLayout!=null)return dashboardLayout;
            try{
                var saved=File.Exists(DashboardLayoutPath)?JsonSerializer.Deserialize<DashboardLayoutOptions>(File.ReadAllText(DashboardLayoutPath)):null;
                dashboardLayout=saved is {Scale:>=60 and <=120}?saved:new();
            }catch{dashboardLayout=new();}
            return dashboardLayout;
        }
    }
    void SaveDashboardLayout(DashboardLayoutOptions value)
    {
        if(!testMode){Directory.CreateDirectory(root);AtomicText(DashboardLayoutPath,JsonSerializer.Serialize(value));}
        dashboardLayout=value;
    }
    void AddDashboardLayoutControls(TableLayoutPanel stack,Control details)
    {
        var row=new FlowLayoutPanel{AutoSize=true,WrapContents=true,Margin=new Padding(0,0,0,6)};
        row.Controls.Add(new Label{Text="Veľkosť dashboardu",AutoSize=true,Margin=new Padding(0,6,8,0)});
        var size=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=90};
        size.Items.AddRange(new object[]{60,70,80,90,100,110,120});
        size.SelectedItem=DashboardLayout.Scale;
        size.Format+=(_,e)=>e.Value=e.ListItem+" %";
        size.SelectedIndexChanged+=(_,_)=>{
            if(size.SelectedItem is int scale){
                SaveDashboardLayout(DashboardLayout with{Scale=scale});
                Navigate("Dashboard");
            }
        };
        row.Controls.Add(size);
        var toggle=new CheckBox{Appearance=Appearance.Button,AutoSize=true,Text="Podrobnosti synchronizácie",Checked=DashboardLayout.TechnicalDetails,Margin=new Padding(10,0,0,0)};
        toggle.CheckedChanged+=(_,_)=>{
            details.Visible=toggle.Checked;
            SaveDashboardLayout(DashboardLayout with{TechnicalDetails=toggle.Checked});
        };
        row.Controls.Add(toggle);
        Put(stack,row);
        details.Visible=DashboardLayout.TechnicalDetails;
    }
}
