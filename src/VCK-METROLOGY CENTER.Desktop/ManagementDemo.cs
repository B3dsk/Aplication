#if VCK_DEMO
using System.Data;
namespace CckMc.Desktop;

internal sealed partial class MainWindow
{
    static DataTable InitialDemo()
    {
        var t=new DataTable();
        foreach(var name in new[]{"ID","Meradlo","Výrobca","Sériové číslo","Oddelenie","Posledná kalibrácia","Interval (mesiace)","Stav"})
            t.Columns.Add(name);
        void Add(string number,string name,string team,int? offset,string status="valid")
        {
            string? last=offset.HasValue?DateTime.Today.AddDays(offset.Value).AddMonths(-12).ToString("yyyy-MM-dd"):null;
            var id="DEMO-"+number;
            t.Rows.Add(id,name,"DemoLab","S-"+number,team,last,"12",status);
        }
        Add("001","Digitálne posuvné meradlo","Výroba",-5);
        Add("002","Momentový kľúč","Montáž",10);
        Add("003","Multimeter","Údržba",90);
        Add("004","Číselníkový odchýlkomer","Kontrola kvality",null,"unreviewed");
        Add("005","Tlakomer","Výroba",45);
        Add("006","Mikrometer","Kontrola kvality",120);
        string[] names=["Výškomer","Hĺbkomer","Teplomer","Digitálne váhy","Dutinomer","Kaliber M8","Uhlomer","Otáčkomer","Ampérmeter","Vlhkomer","Silomer","Koncová mierka","Drsnomer","Tvrdomer","Laserový diaľkomer","Stopky","Posuvné meradlo 300 mm","Mikrometer 25–50 mm","Tlakomer 10 bar"];
        string[] teams=["Výroba","Montáž","Údržba","Kontrola kvality"];
        for(int i=0;i<names.Length;i++)
            Add((i+7).ToString("000"),names[i],teams[i%4],(i*37)%270-30,i==15?"retired":"valid");
        t.PrimaryKey=[t.Columns["ID"]!];
        return t;
    }

    static bool HasCertificate(DataRow row)=>row["ID"].ToString() is "DEMO-001" or "DEMO-002" or "DEMO-003";
    static string DemoResult(DataRow row)=>row.IsNull("Posledná kalibrácia")?"Bez záznamu":"Vyhovuje"+(HasCertificate(row)?" • K-"+row["ID"].ToString()![5..]:"");

    DataTable demoData=InitialDemo();
    int nextDemo=26;
    DataTable DemoRows(string search="",string? exact=null)
    {
        var table=demoData.Clone();
        foreach(DataRow r in demoData.Rows)
            if(exact!=null ? (string)r["ID"]==exact :
                string.Join(" ",r.ItemArray).Contains(search,StringComparison.CurrentCultureIgnoreCase))
                table.ImportRow(r);
        return table;
    }

    void RestoreDemo()
    {
        demoData.Dispose();
        demoData=InitialDemo();
        nextDemo=26;
    }

    Task ResetDemo()
    {
        if(MessageBox.Show(this,"Zahodiť všetky zmeny a obnoviť 25 ukážkových meradiel a certifikáty?","Obnoviť DEMO",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
        {
            RestoreDemo();
            search.Clear();
            Navigate(page);
        }
        return Task.CompletedTask;
    }

    Task DemoSelected(bool delete)
    {
        if(grid.CurrentRow?.Cells["ID"].Value is not string id || demoData.Rows.Find(id) is not DataRow row)
        {
            UiLanguage.Message(this,"Vyberte meradlo.");
            return Task.CompletedTask;
        }
        if(!delete)return DemoEdit(row);
        if(MessageBox.Show(this,$"Vymazať {id} – {row["Meradlo"]} z ukážky?","DEMO",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
        {
            demoData.Rows.Remove(row);
            Navigate(page);
        }
        return Task.CompletedTask;
    }

    void SaveDemo(DataRow? existing,string name,string maker,string serial,string team,string date,int interval)
    {
        var r=existing??demoData.NewRow();
        if(existing==null)r["ID"]=$"DEMO-{nextDemo++:000}";
        r["Meradlo"]=name;
        r["Výrobca"]=maker;
        r["Sériové číslo"]=serial;
        r["Oddelenie"]=team;
        r["Posledná kalibrácia"]=date==""?DBNull.Value:date;
        r["Interval (mesiace)"]=interval.ToString();
        if(existing==null || (string)r["Stav"]!="retired")r["Stav"]=date==""?"unreviewed":"valid";
        if(existing==null)demoData.Rows.Add(r);
    }

    Task DemoEdit(DataRow? row)
    {
        using var form=new EntryDialog(row==null?"Nové meradlo • DEMO":"Upraviť • "+row["ID"],uiZoom);
        string Field(string key,string fallback="")=>row?[key]?.ToString()??fallback;
        form.Section("Meradlo • zmeny platia do ukončenia DEMO");
        form.TextField("title","Meradlo *",Field("Meradlo"));
        form.TextField("maker","Výrobca",Field("Výrobca","DemoLab"));
        form.TextField("serial","Sériové číslo",Field("Sériové číslo"));
        form.TextField("team","Oddelenie *",Field("Oddelenie","Výroba"));
        form.TextField("last","Posledná kalibrácia (rrrr-mm-dd)",Field("Posledná kalibrácia",DateTime.Today.ToString("yyyy-MM-dd")));
        form.TextField("months","Interval v mesiacoch *",Field("Interval (mesiace)","12"));
        while(form.ShowDialog(this)==DialogResult.OK)
        {
            string last=form.Value("last");
            if(last!="" && (!DateTime.TryParseExact(last,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var date)||date>DateTime.Today))
            {UiLanguage.Message(this,"Zadajte platný dátum do dnešného dňa vo formáte rrrr-mm-dd alebo nechajte pole prázdne.");continue;}
            if(!int.TryParse(form.Value("months"),out var months)||months<1||months>1200)
            {UiLanguage.Message(this,"Interval musí byť od 1 do 1200 mesiacov.");continue;}
            SaveDemo(row,form.Value("title"),form.Value("maker"),form.Value("serial"),form.Value("team"),last,months);
            search.Clear();
            Navigate("Meradlá");
            break;
        }
        return Task.CompletedTask;
    }

    static string DemoPdf(DataRow r)=>Path.Combine(AppContext.BaseDirectory,"Certificates",r["ID"]+".pdf");
    static async Task DemoCertificate(DataRow row,Form owner)
    {
        try
        {
            var path=DemoPdf(row);
            await CertificatePreview.ShowAsync(owner,Path.GetFileName(path),File.ReadAllBytes(path));
        }
        catch(Exception ex){UiLanguage.Message(owner,ex.Message);}
    }

    internal void VerifyDemo()
    {
        void Check(bool ok){if(!ok)throw new InvalidOperationException("DEMO test failed: "+page+" "+state.Text);}
        Check(demoData.Rows.Count==25);
        Check(CanReviewCalibration());
        CalibrationDraftEngine.Verify();
        EntryDialog.VerifyCalibrationExit(this);
        foreach(var target in new[]{"Dashboard","Meradlá","Kalibrácie","Upozornenia","Certifikáty","Oddelenia","Nastavenia","Admin zóna","Interná kalibrácia DEV","Meradlá"})
        {
            Navigate(target);
            Application.DoEvents();
            Check(page==target && !state.Text.StartsWith("Chyba"));
            Check(!surface.Controls.OfType<TableLayoutPanel>().SelectMany(t=>t.Controls.Cast<Control>()).Any(c=>c.Text.StartsWith("Chyba pri načítaní")));
        }
        Check(grid.Rows.Count==25);
        SaveDemo(null,"Test","Lab","T1","Team","2024-01-01",12);
        var row=demoData.Rows.Find("DEMO-026")!;
        SaveDemo(row,"Changed","Lab","T2","Team","2025-01-01",6);
        Check(DemoRows("Changed").Rows.Count==1);
        demoData.Rows.Remove(row);
        demoData.Rows.RemoveAt(0);
        Check(demoData.Rows.Count==24);
        RestoreDemo();
        Check(demoData.Rows.Count==25 && demoData.AsEnumerable().Count(HasCertificate)==3);
        foreach(var r in demoData.AsEnumerable().Where(HasCertificate))
        {
            using var pdf=UglyToad.PdfPig.PdfDocument.Open(DemoPdf(r));
            Check(pdf.NumberOfPages==1 && pdf.GetPage(1).Text.Contains((string)r["ID"]));
        }
    }

    void DemoPage(TableLayoutPanel stack)
    {
        var data=Terms();
        stack.Disposed+=(_,_)=>data.Dispose();
        if(page=="Certifikáty")
        {
            Put(stack,Note(data.AsEnumerable().Any(HasCertificate)?"Archív PDF • pôvodné údaje ku dňu kalibrácie":"Žiadne certifikáty. Obnovte DEMO pre pôvodné ukážky."));
            foreach(var r in data.AsEnumerable().Where(HasCertificate))
                Put(stack,ActionButton($"{DemoResult(r)}    •    {r["ID"]}    {r["Meradlo"]}",()=>{
                    return DemoCertificate(r,this);
                }));
            return;
        }
        var table=new DataTable();
        if(page=="Oddelenia")
        {
            table.Columns.Add("Oddelenie");table.Columns.Add("Počet meradiel",typeof(int));
            foreach(var g in data.AsEnumerable().GroupBy(r=>r["Oddelenie"]))table.Rows.Add(g.Key,g.Count());
        }
        else if(page is "Externé kalibrácie" or "Príjem / výdaj")
        {
            foreach(var key in new[]{"ID","Meradlo","Oddelenie","Stav"})table.Columns.Add(key);
            foreach(var r in data.AsEnumerable().Take(2))
                table.Rows.Add(r["ID"],r["Meradlo"],r["Oddelenie"],page=="Externé kalibrácie"?"Plánované • DemoLab":"Prijaté");
        }
        else
        {
            Put(stack,Note("DEMO • admin • Administrátor. Správa účtov a synchronizácia sú vypnuté."));
            return;
        }
        AddReadGrid(stack,table);
    }
}
#endif
