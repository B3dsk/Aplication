using System.Data;
using System.Drawing.Printing;
using Microsoft.Data.Sqlite;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    SqliteConnection OpenExternalCalibration()
    {
        if(!IsAdmin)throw new UnauthorizedAccessException();
        var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Database,Mode=SqliteOpenMode.ReadWrite}.ToString());
        try{db.Open();ExternalCalibrationStore.Ensure(db);return db;}catch{db.Dispose();throw;}
    }
    void ExternalCalibrationPage(TableLayoutPanel stack)
    {
        if(!IsAdmin)return;
        if(testMode||!File.Exists(Database)){Put(stack,Note("Najprv importujte testovaciu databázu."));return;}
        using var db=OpenExternalCalibration();
        var card=WorkspaceCard();
        Put(card,Heading("Nová zásielka"));
        var lab=new TextBox{PlaceholderText="Laboratórium"};
        var order=new TextBox{PlaceholderText="Číslo objednávky"};
        var due=new DateTimePicker{Value=DateTime.Today.AddDays(7),MinDate=DateTime.Today};
        var note=new TextBox{PlaceholderText="Poznámka"};
        Put(card,lab);Put(card,order);Put(card,Note("Plánovaný návrat"));Put(card,due);Put(card,note);
        var list=new CheckedListBox{Height=180,CheckOnClick=true};
        var assets=new List<string>();
        using(var cmd=db.CreateCommand()){
            cmd.CommandText="SELECT asset_id,name FROM instrument WHERE coalesce(metrological_state,'')!='retired' AND asset_id NOT IN (SELECT asset_id FROM external_calibration_item WHERE status NOT IN ('closed','cancelled')) ORDER BY asset_id";
            using var reader=cmd.ExecuteReader();
            while(reader.Read()){assets.Add(reader.GetString(0));list.Items.Add(reader.GetString(0)+" — "+reader.GetString(1));}
        }
        Put(card,list);
        Put(card,ActionButton("Vytvoriť zásielku",()=>{
            using var conn=OpenExternalCalibration();
            ExternalCalibrationStore.Create(conn,lab.Text,order.Text,due.Value.ToString("yyyy-MM-dd"),note.Text,currentUser.Name,list.CheckedIndices.Cast<int>().Select(i=>assets[i]));
            Navigate("Externé kalibrácie");return Task.CompletedTask;
        }));Put(stack,card);
        var table=new DataTable();
        using(var cmd=db.CreateCommand()){
            cmd.CommandText="SELECT s.id AS ID,s.laboratory AS Laboratórium,s.planned_return AS Návrat,i.asset_id AS Meradlo,i.name AS Názov,i.serial AS Sériové_číslo,i.status AS Stav FROM external_calibration_shipment s JOIN external_calibration_item i ON i.shipment_id=s.id ORDER BY s.id DESC,i.asset_id";
            using var reader=cmd.ExecuteReader();table.Load(reader);
        }
        var view=new DataGridView{DataSource=table,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,MultiSelect=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.DisplayedCells,Height=260};
        view.Disposed+=(s,e)=>table.Dispose();Put(stack,view);
        foreach(var pair in new[]{("Odoslať","sent"),("V laboratóriu","laboratory"),("Prevziať","returned"),("Zrušiť prípravu","cancelled"),("Ukončiť po kontrole","closed")}){
            Put(stack,ActionButton(pair.Item1,()=>{
                var row=view.CurrentRow??throw new InvalidOperationException("Select instrument.");
                using var conn=OpenExternalCalibration();
                ExternalCalibrationStore.Transition(conn,Convert.ToInt64(row.Cells["ID"].Value),Convert.ToString(row.Cells["Meradlo"].Value)!,Convert.ToString(row.Cells["Stav"].Value)!,pair.Item2,currentUser.Name);
                Navigate("Externé kalibrácie");return Task.CompletedTask;
            }));
        }
        Put(stack,ActionButton("Náhľad tlače zásielky",()=>{
            var row=view.CurrentRow??throw new InvalidOperationException("Select shipment.");
            PrintExternalShipment(Convert.ToInt64(row.Cells["ID"].Value));return Task.CompletedTask;
        }));
    }
    void PrintExternalShipment(long id)
    {
        using var db=OpenExternalCalibration();
        var lines=new List<string>();
        using(var cmd=db.CreateCommand()){
            cmd.CommandText="SELECT laboratory,order_number,planned_return,note FROM external_calibration_shipment WHERE id=$id";
            cmd.Parameters.AddWithValue("$id",id);using var r=cmd.ExecuteReader();
            if(!r.Read())throw new InvalidOperationException("Shipment not found.");
            lines.Add("Laboratórium: "+r.GetString(0));lines.Add("Objednávka: "+r.GetString(1));lines.Add("Plánovaný návrat: "+r.GetString(2));lines.Add("Poznámka: "+r.GetString(3));
        }
        using(var cmd=db.CreateCommand()){
            cmd.CommandText="SELECT asset_id,name,serial FROM external_calibration_item WHERE shipment_id=$id AND status!='cancelled' ORDER BY asset_id";
            cmd.Parameters.AddWithValue("$id",id);using var r=cmd.ExecuteReader();
            while(r.Read())lines.Add(r.GetString(0)+" | "+r.GetString(1)+" | "+r.GetString(2));
        }
        using var doc=new PrintDocument{DocumentName="EK-"+id};
        using var heading=new Font("Segoe UI",15,FontStyle.Bold);
        using var body=new Font("Segoe UI",10);
        int index=0;
        doc.BeginPrint+=(s,e)=>index=0;
        doc.PrintPage+=(s,e)=>{
            var g=e.Graphics!;var bounds=e.MarginBounds;float y=bounds.Top;
            g.DrawString("VCK METROLOGY CENTER — EK-"+id,heading,Brushes.Black,bounds.Left,y);y+=heading.GetHeight(g)+15;
            while(index<lines.Count){
                float h=Math.Min(bounds.Height-heading.GetHeight(g)-20,g.MeasureString(lines[index],body,bounds.Width).Height+8);
                if(y+h>bounds.Bottom){e.HasMorePages=true;return;}
                g.DrawString(lines[index++],body,Brushes.Black,new RectangleF(bounds.Left,y,bounds.Width,h));y+=h;
            }
            e.HasMorePages=false;
        };
        using var preview=new PrintPreviewDialog{Document=doc,Width=1000,Height=750};preview.ShowDialog(this);
    }
}
