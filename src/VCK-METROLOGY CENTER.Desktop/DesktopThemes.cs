using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
namespace CckMc.Desktop;

internal sealed record DesktopPalette(string Id,string Name,string NameEn,string NameCs,Color Accent,Color Heading,Color Background,Color Card,Color Side,Color Text,Color Muted,Color Border,Color Selection,Color Danger,Color Good,Color AlertBackground);
internal static class DesktopThemes
{
    static Color C(string hex)=>ColorTranslator.FromHtml("#"+hex);
    static DesktopPalette Light(string id,string name,string en,string cs,string accent,string bg,string side,string selection)=>new(id,name,en,cs,C(accent),C(accent),C(bg),Color.White,C(side),C("192A37"),C("536575"),C("D7E1E9"),C(selection),C("A62128"),C("1C6E42"),C("FDEEEE"));
    static DesktopPalette Dark(string id,string name,string en,string cs,string accent,string heading,string bg,string card,string side,string selection)=>new(id,name,en,cs,C(accent),C(heading),C(bg),C(card),C(side),C("F0F4FA"),C("B6C5D5"),C("526178"),C(selection),C("FF9A9F"),C("79D8A7"),C("50282E"));
    internal static readonly DesktopPalette[] All=[
        Light("classic","VCK klasická","VCK Classic","VCK klasická","1958CA","F4F7FA","ECF2FB","DBEAFE"),
        Light("cobalt","Kobaltová","Cobalt","Kobaltová","174AA1","F0F5FF","DCE8FC","C5D9FA"),
        Light("teal","Tyrkysová","Teal","Tyrkysová","13665F","F0FAF8","DDF3ED","C5E8E2"),
        Light("forest","Lesná","Forest","Lesní","285B39","F3F8F1","DFEDDE","CDE5CB"),
        Light("violet","Fialová","Violet","Fialová","613A91","F8F4FC","EDE2F7","E4D2F5"),
        Light("amber","Jantárová","Amber","Jantarová","825016","FFF9EE","F7EAD3","F6E0B5"),
        Light("wine","Bordová","Burgundy","Vínová","823B4D","FCF5F6","F2DFE4","F0CAD4"),
        Light("graphite","Grafitová","Graphite","Grafitová","424A55","F4F5F6","E6E8EB","DADFE4"),
        Light("steel","Oceľová","Steel","Ocelová","385C72","F0F5F8","DFE8EF","D1E0EB"),
        Dark("night","Tmavá grafitová","Dark Graphite","Tmavá grafitová","414C5C","CAD5E4","181B20","242A32","20252D","455366"),
        Dark("midnight","Polnočná modrá","Midnight Blue","Půlnoční modrá","28548A","91BDF9","101927","1B293C","142235","304D75"),
        Dark("ocean","Tmavý oceán","Dark Ocean","Tmavý oceán","22656C","82D8DE","102327","19343A","142B30","2E5660"),
        Dark("darkforest","Tmavý les","Dark Forest","Tmavý les","325E43","9BDDAB","17231B","23362A","1B2C20","3C5843"),
        Dark("plum","Tmavá slivková","Dark Plum","Tmavá švestková","674575","DDB4F2","251C2B","36283F","302337","574261"),
        Dark("contrast","Vysoký kontrast","High Contrast","Vysoký kontrast","303030","FFDF75","000000","111111","080808","454545")
    ];
    internal static DesktopPalette Current {get;private set;}=All[0];
    internal static bool IsClassic=>Current.Id=="classic";
    static string PathFor(string user)=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),StartupBrand.DataFolder,"data","themes",Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(user.Trim().Normalize().ToUpperInvariant())))+".txt");
    internal static void Load(string user)
    {
        Current=All[0];
        try{var file=PathFor(user);if(File.Exists(file))Set(File.ReadAllText(file).Trim());}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal static void Set(string id)=>Current=All.FirstOrDefault(x=>x.Id==id)??All[0];
    internal static void Save(string user,string id)
    {
        var file=PathFor(user);Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(temp,id);File.Move(temp,file,true);}finally{if(File.Exists(temp))File.Delete(temp);}
    }
    sealed record Original(Color Back,Color Fore);
    static readonly ConditionalWeakTable<Control,Original> OriginalColors=new();
    static bool Eq(Color c,int r,int g,int b)=>c.ToArgb()==Color.FromArgb(r,g,b).ToArgb();
    static bool NearWhite(Color c)=>c.R>=225&&c.G>=225&&c.B>=225;
    internal static Color Fore(Color c,bool accent=false)
    {
        if(IsClassic)return c;
        var p=Current;
        if(accent)return Color.White;
        if(c==Color.DarkRed||Eq(c,166,33,40)||c.R>100&&c.R>c.G*1.6&&c.R>c.B*1.4)return p.Danger;
        if(c.G>c.R*1.4&&c.G>c.B*1.2)return p.Good;
        if(Eq(c,24,59,86))return p.Heading;
        if(Eq(c,83,101,117))return p.Muted;
        return p.Text;
    }
    internal static Color Back(Color c)
    {
        if(IsClassic)return c;
        var p=Current;
        if(Eq(c,24,59,86))return p.Accent;
        if(Eq(c,234,241,247)||Eq(c,230,237,243)||Eq(c,239,244,248))return p.Side;
        if(Eq(c,218,228,235)||Eq(c,225,232,237))return p.Border;
        if(Eq(c,215,232,244)||Eq(c,211,226,239))return p.Selection;
        if(Eq(c,253,238,238)||Eq(c,248,216,216))return p.AlertBackground;
        if(Eq(c,244,247,250)||Eq(c,244,247,249))return p.Background;
        if(c==Color.Transparent)return c;
        return NearWhite(c)?p.Card:p.Background;
    }
    internal static void Grid(DataGridView g)
    {
        var p=Current;
        g.BackgroundColor=p.Card;g.GridColor=p.Border;g.EnableHeadersVisualStyles=false;
        g.ColumnHeadersDefaultCellStyle.BackColor=p.Side;
        g.ColumnHeadersDefaultCellStyle.ForeColor=p.Text;
        g.ColumnHeadersDefaultCellStyle.SelectionBackColor=p.Selection;
        g.ColumnHeadersDefaultCellStyle.SelectionForeColor=p.Text;
        g.DefaultCellStyle.BackColor=p.Card;g.DefaultCellStyle.ForeColor=p.Text;
        g.DefaultCellStyle.SelectionBackColor=p.Selection;g.DefaultCellStyle.SelectionForeColor=p.Text;
        g.AlternatingRowsDefaultCellStyle.BackColor=p.Background;g.AlternatingRowsDefaultCellStyle.ForeColor=p.Text;
        g.RowHeadersDefaultCellStyle.BackColor=p.Side;g.RowHeadersDefaultCellStyle.ForeColor=p.Text;
        foreach(DataGridViewColumn col in g.Columns){col.DefaultCellStyle.ForeColor=col.Name=="ID"?p.Heading:p.Text;col.DefaultCellStyle.SelectionForeColor=p.Text;}
    }
    // A restrained neutral fill remains visibly different from editable fields
    // in both light and dark themes. Text stays high contrast and selectable.
    internal static Color ReadOnlyFieldBack
    {
        get{
            var p=Current;const double shade=0.17;
            int Mix(int a,int b)=>(int)Math.Round(a*(1-shade)+b*shade);
            return Color.FromArgb(Mix(p.Card.R,p.Muted.R),Mix(p.Card.G,p.Muted.G),Mix(p.Card.B,p.Muted.B));
        }
    }
    internal static void StyleEntryText(TextBoxBase box)
    {
        // Record the base colors before state styling so switching the theme
        // or toggling ReadOnly cannot permanently turn an editable box grey.
        OriginalColors.GetValue(box,k=>new(k.BackColor,k.ForeColor));
        box.BackColor=box.ReadOnly?ReadOnlyFieldBack:Current.Card;
        box.ForeColor=Current.Text;
    }
    internal static void Apply(Control c)
    {
        var raw=OriginalColors.GetValue(c,k=>new(k.BackColor,k.ForeColor));
        if(c is DataGridView grid){Grid(grid);return;}
        var p=Current;
        if(IsClassic){if(c.BackColor!=raw.Back)c.BackColor=raw.Back;if(c.ForeColor!=raw.Fore)c.ForeColor=raw.Fore;}
        else{
            var accent=Eq(raw.Back,24,59,86);
            if(c is TextBoxBase or ComboBox or ListBox or DateTimePicker or NumericUpDown)
                c.BackColor=p.Card;
            else c.BackColor=Back(raw.Back);
            // White title text on a primary-colored container remains white.
            var onAccent=accent||c.Parent!=null&&c.Parent.BackColor==p.Accent;
            c.ForeColor=Fore(raw.Fore,onAccent);
        }
        if(c is TextBoxBase {ReadOnly:true} locked){locked.BackColor=ReadOnlyFieldBack;locked.ForeColor=p.Text;}
        if(c is Button b&&b.FlatStyle==FlatStyle.Flat){
            if(!IsClassic){b.FlatAppearance.BorderColor=p.Border;b.FlatAppearance.MouseOverBackColor=p.Selection;b.FlatAppearance.MouseDownBackColor=p.Selection;}
            else{b.FlatAppearance.BorderColor=Color.FromArgb(218,228,235);b.FlatAppearance.MouseOverBackColor=Color.FromArgb(234,241,247);}
            if(IsClassic&&raw.Back.ToArgb()==Color.FromArgb(24,59,86).ToArgb())
                b.BackColor=p.Accent;
            if(b.BackColor==p.Accent)
            {
                b.FlatAppearance.BorderColor=p.Accent;
                b.FlatAppearance.MouseOverBackColor=ControlPaint.Dark(p.Accent,0.12f);
                b.FlatAppearance.MouseDownBackColor=ControlPaint.Dark(p.Accent,0.25f);
            }
        }
        foreach(Control child in c.Controls)Apply(child);
    }
    internal static string Name(DesktopPalette p)=>UiLanguage.Current switch{"en"=>p.NameEn,"cs"=>p.NameCs,_=>p.Name};
    internal static void Verify()
    {
        if(All.Length<15||All.Select(x=>x.Id).Distinct().Count()!=All.Length)throw new Exception("Theme catalog regression.");
        foreach(var p in All){
            Set(p.Id);using var panel=new Panel{BackColor=Color.White};using var label=new Label{ForeColor=Color.FromArgb(166,33,40)};panel.Controls.Add(label);Apply(panel);
            if(!IsClassic&&(panel.BackColor!=p.Card||label.ForeColor!=p.Danger))throw new Exception("Theme mapping regression "+p.Id);
            using var editable=new TextBox{BackColor=Color.White};using var locked=new TextBox{ReadOnly=true,BackColor=Color.White};
            panel.Controls.Add(editable);panel.Controls.Add(locked);Apply(panel);
            if(locked.BackColor!=ReadOnlyFieldBack||locked.BackColor==editable.BackColor||locked.ForeColor!=p.Text||!locked.ReadOnly||editable.ReadOnly)
                throw new Exception("Read-only text field appearance regression "+p.Id);
        }
        Set("classic");
    }
}
internal sealed partial class MainWindow
{
    void AddThemeSettings(TableLayoutPanel stack)
    {
        var card=WorkspaceCard();Put(card,Heading("Farebná téma"));
        Put(card,Note("Téma sa mení okamžite a ukladá samostatne pre prihláseného používateľa."));
        var picker=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
        picker.Items.AddRange(DesktopThemes.All.Select(x=>(object)DesktopThemes.Name(x)).ToArray());
        picker.SelectedIndex=Array.FindIndex(DesktopThemes.All,x=>x.Id==DesktopThemes.Current.Id);
        picker.SelectedIndexChanged+=(s,e)=>{
            if(busy||picker.SelectedIndex<0)return;
            var id=DesktopThemes.All[picker.SelectedIndex].Id;
            if(id==DesktopThemes.Current.Id)return;
            try{
                if(!testMode)DesktopThemes.Save(currentUser.Name,id);
                DesktopThemes.Set(id);
                BeginInvoke(new Action(()=>{if(!IsDisposed){Navigate("Nastavenia");ApplyZoom(uiZoom);}}));
            }catch(Exception ex){UiLanguage.Message(this,ex.Message,"VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Error);}
        };
        Put(card,picker);Put(stack,card);
    }
    void ApplyCurrentTheme()
    {
        DesktopThemes.Apply(this);
        // Sidebar navigation and counters are live, not fixed original colors.
        RefreshSidebar();
        StyleGrid(grid,BodyFont);
    }
}
