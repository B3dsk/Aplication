using System.Data;
namespace CckMc.Desktop;

internal sealed partial class MainWindow
{
    static DataTable DemoRows(string search="")
    {
        var t=new DataTable();
        foreach(var name in new[]{"ID","Meradlo","Výrobca","Sériové číslo","Oddelenie","Posledná kalibrácia","Interval (mesiace)","Stav"})
            t.Columns.Add(name);
        void Add(string number,string name,string team,int? offset,string status="valid")
        {
            string? last=offset.HasValue?DateTime.Today.AddDays(offset.Value).AddMonths(-12).ToString("yyyy-MM-dd"):null;
            var id="DEMO-"+number;
            if($"{id} {name} S-{number} {team}".Contains(search,StringComparison.CurrentCultureIgnoreCase))
                t.Rows.Add(id,name,"DemoLab","S-"+number,team,last,"12",status);
        }
        Add("001","Digitálne posuvné meradlo","Výroba",-5);
        Add("002","Momentový kľúč","Montáž",10);
        Add("003","Multimeter","Údržba",90);
        Add("004","Číselníkový odchýlkomer","Kontrola kvality",null,"unreviewed");
        Add("005","Tlakomer","Výroba",45);
        Add("006","Mikrometer","Kontrola kvality",120);
        return t;
    }

    static bool HasCertificate(DataRow row)=>row["ID"].ToString() is "DEMO-001" or "DEMO-002" or "DEMO-003";
    static string DemoResult(DataRow row)=>row.IsNull("Posledná kalibrácia")?"Bez záznamu":"Vyhovuje"+(HasCertificate(row)?" • K-"+row["ID"].ToString()![5..]:"");

    void DemoCertificate(DataRow row,Form owner)
    {
        using var card=new EntryDialog("Kalibračný certifikát • DEMO",uiZoom,readOnly:true);
        card.Section("DemoLab • ukážka bez metrologickej platnosti");
        foreach(var key in new[]{"ID","Meradlo","Sériové číslo","Oddelenie","Posledná kalibrácia","Nasledujúca kalibrácia"})
            card.ReadField(key,key,row[key] is DateTime d?d.ToString("dd.MM.yyyy"):row[key].ToString()!);
        card.ReadField("result","Výsledok a číslo certifikátu",DemoResult(row));
        card.ShowDialog(owner);
    }

    void DemoPage(TableLayoutPanel stack)
    {
        using var data=Terms();
        if(page=="Certifikáty")
        {
            foreach(var r in data.AsEnumerable().Where(HasCertificate))
                Put(stack,ActionButton($"{DemoResult(r)}    •    {r["ID"]}    {r["Meradlo"]}",()=>{
                    DemoCertificate(r,this);return Task.CompletedTask;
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
            Put(stack,Note("DEMO • admin • Administrátor. Správa účtov, zápis a synchronizácia sú vypnuté."));
            return;
        }
        AddReadGrid(stack,table);
    }
}
