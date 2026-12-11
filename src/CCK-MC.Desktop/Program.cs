using System.Data;
using System.Diagnostics;
using CckMc;
using Microsoft.Data.Sqlite;
namespace CckMc.Desktop;
internal static class DesktopProgram
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainWindow());
    }
}
internal sealed class MainWindow:Form
{
    readonly string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CCK-MC","data");
    readonly DataGridView grid=new(){Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.DisplayedCells,SelectionMode=DataGridViewSelectionMode.FullRowSelect};
    readonly Label state=new(){Dock=DockStyle.Bottom,Height=35,Padding=new Padding(8)};
    readonly FlowLayoutPanel bar=new(){Dock=DockStyle.Top,Height=55,Padding=new Padding(8)};
    readonly TextBox search=new(){Width=220,PlaceholderText="ID alebo názov"};
    string Database=>Path.Combine(root,"CCK-MC.db");
    string Mirror=>Path.Combine(root,"Excel");
    bool busy;
    public MainWindow()
    {
        Text="VCK Metrology Center | CCK-MC 0.3.0 DEV";Width=1200;Height=740;MinimumSize=new Size(850,500);
        StartPosition=FormStartPosition.CenterScreen;
        Directory.CreateDirectory(root);
        var header=new Label{Dock=DockStyle.Top,Height=64,Text="VCK Metrology Center   |   Lokálny testovací režim",Font=new Font("Segoe UI",18,FontStyle.Bold),ForeColor=Color.White,BackColor=Color.FromArgb(24,59,86),Padding=new Padding(14)};
        Controls.Add(grid);Controls.Add(state);Controls.Add(bar);Controls.Add(header);
        Add("Import XLSX",async()=>await Import());
        Add("Obnoviť",()=>{LoadRows();return Task.CompletedTask;});
        Add("Vytvoriť Excel",async()=>await Run(()=>ExcelMirror.Publish(Database,Mirror)));
        Add("Otvoriť Excel",()=>{var path=Path.Combine(Mirror,"CCK-MC_Evidencia.xlsx");if(!File.Exists(path))throw new IOException("Najprv vytvorte Excel.");Process.Start(new ProcessStartInfo(path){UseShellExecute=true});return Task.CompletedTask;});
        bar.Controls.Add(search);search.TextChanged+=(s,e)=>{if(!busy)LoadRows();};
        Shown+=(s,e)=>LoadRows();
    }
    void Add(string text,Func<Task> action)
    {
        var b=new Button{Text=text,AutoSize=true,Height=32};bar.Controls.Add(b);
        b.Click+=async(s,e)=>{if(busy)return;try{await action();}catch(Exception ex){MessageBox.Show(this,ex.Message,"CCK-MC",MessageBoxButtons.OK,MessageBoxIcon.Error);}};
    }
    async Task Import()
    {
        if(File.Exists(Database))throw new InvalidOperationException("Databáza už existuje. Opakovaný import zatiaľ nie je povolený.");
        using var picker=new OpenFileDialog{Filter="Excel (*.xlsx)|*.xlsx",CheckFileExists=true};
        if(picker.ShowDialog(this)!=DialogResult.OK)return;
        var path=picker.FileName;
        await Run(()=>{
            if(CckMc.Program.Main(["import",path,Database])!=0)throw new InvalidDataException("Import zlyhal. Skontrolujte štruktúru testovacieho XLSX.");
            try{ExcelMirror.Publish(Database,Mirror);}catch(Exception ex){return "Databáza uložená, Excel sa nepodarilo vytvoriť: "+ex.Message;}
            return "Import a Excel pripravené.";
        });
    }
    async Task Run(Func<string> job)
    {
        busy=true;bar.Enabled=false;state.Text="Spracúvam...";
        try{var message=await Task.Run(job);LoadRows();state.Text=message;}
        finally{busy=false;bar.Enabled=true;}
    }
    void LoadRows()
    {
        if(!File.Exists(Database)){state.Text="Testovací režim – importujte anonymizovaný Excel.";return;}
        try{
            using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Database,Mode=SqliteOpenMode.ReadOnly}.ToString());
            db.Open();using var cmd=db.CreateCommand();
            cmd.CommandText="SELECT i.asset_id AS 'ID',i.name AS 'Meradlo',i.manufacturer AS 'Výrobca',i.serial AS 'Sériové číslo',d.name AS 'Oddelenie',i.last_calibration AS 'Posledná kalibrácia',i.interval_months AS 'Interval (mesiace)',i.metrological_state AS 'Stav',i.needs_review AS 'Kontrola' FROM instrument i JOIN department d ON d.id=i.department_id WHERE instr(lower(i.asset_id||' '||i.name||' '||coalesce(i.serial,'')),lower($q))>0 OR $q='' ORDER BY i.asset_id";
            cmd.Parameters.AddWithValue("$q",search.Text.Trim());using var reader=cmd.ExecuteReader();var table=new DataTable();table.Load(reader);grid.DataSource=table;state.Text=$"Zobrazených meradiel: {table.Rows.Count} | iba testovacie údaje";
        }catch(Exception ex){state.Text="Chyba databázy: "+ex.Message;}
    }
}
