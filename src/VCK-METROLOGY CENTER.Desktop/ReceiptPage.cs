using System.Data;
namespace CckMc.Desktop;
internal sealed partial class MainWindow
{
    string receiptFilter="Otvorené",receiptSearch="";
    void ReceiptPage(TableLayoutPanel stack)
    {
        Put(stack,Note("Prijatie, spracovanie a výdaj jednotlivých meradiel. Vyberte položku a vykonajte požadovaný úkon."));
        var bar=new FlowLayoutPanel{AutoSize=true,WrapContents=true};
        bar.Controls.Add(ActionButton("+ Nový príjem",NewReceipt));
        bar.Controls.Add(ActionButton("+ Nové meradlo a príjem",()=>NewReceiptCore(true)));
        bar.Controls.Add(ActionButton("Obnoviť",()=>{Navigate("Príjem / výdaj");return Task.CompletedTask;}));
        Put(stack,bar);
        if(testMode||!File.Exists(Database)){Put(stack,Note("Evidencia zatiaľ nie je načítaná. Nový príjem umožní založiť aj prvé meradlo."));return;}
        LocalRecords.EnsureReceipts(Database);
        using var all=Query("""
        SELECT r.id AS rid,i.id AS iid,w.revision AS rev,r.receipt_number AS 'Číslo príjmu',r.received_on AS 'Prijaté',d.name AS 'Oddelenie',i.asset_id AS 'ID meradla',i.name AS 'Meradlo',r.requested_action AS 'Úkon',w.state AS code,i.metrological_state AS metro,/*review*/i.metrological_state AS review,/*effective*/i.metrological_state AS effective,w.released_on AS 'Vydané',w.calibration_id AS cal,r.handed_by AS handed,r.received_by AS received,r.intake_condition AS condition,r.damage_notes AS damage,r.notes AS notes
        FROM receipt_work w JOIN receipt r ON r.id=w.receipt_id JOIN instrument i ON i.id=w.instrument_id JOIN department d ON d.id=r.department_id ORDER BY r.received_on DESC,r.id DESC,i.asset_id
        """);
        var counts=all.AsEnumerable().GroupBy(r=>r.Field<string>("code")).ToDictionary(g=>g.Key!,g=>g.Count());
        var metrics=MetricGrid();
        AddMetric(metrics,"V dielni",counts.GetValueOrDefault("received")+counts.GetValueOrDefault("internal"),Navy);
        AddMetric(metrics,"Čaká na odoslanie",counts.GetValueOrDefault("waiting"),Navy);
        AddMetric(metrics,"Externe",counts.GetValueOrDefault("external"),Navy);
        AddMetric(metrics,"Na výdaj",counts.GetValueOrDefault("ready"),Color.FromArgb(33,107,71));
        FitDashboardMetrics(metrics);Put(stack,metrics);
        using var orphan=Query("SELECT r.receipt_number AS 'Číslo príjmu',r.instrument_name AS 'Meradlo',r.quantity AS 'Počet',r.workflow_state AS 'Pôvodný stav' FROM receipt r WHERE r.quantity<>(SELECT COUNT(*) FROM receipt_instrument ri WHERE ri.receipt_id=r.id)");
        if(orphan.Rows.Count>0)Put(stack,Note("Pozor: "+orphan.Rows.Count+" importovaných príjmov má nesúlad počtu a väzieb. Vyžadujú ručné overenie."));
        var filter=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=200};
        filter.Items.AddRange(["Otvorené","Všetky","Vydané / stornované"]);filter.SelectedItem=receiptFilter;UiLanguage.Choice(filter);
        var searchBox=new TextBox{Text=receiptSearch,PlaceholderText="Číslo príjmu, ID alebo názov",Width=250};
        var filtersRow=new FlowLayoutPanel{AutoSize=true,WrapContents=true};filtersRow.Controls.Add(filter);filtersRow.Controls.Add(searchBox);Put(stack,filtersRow);
        var data=all.Copy();data.Columns.Add("Stav",typeof(string));data.Columns.Add("Metrologický stav",typeof(string));
        foreach(DataRow r in data.Rows){r["Stav"]=LocalRecords.ReceiptState(Convert.ToString(r["code"])??"");r["Metrologický stav"]=MetroText(Convert.ToString(r["effective"])??"");}
        var view=new DataGridView{ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,RowHeadersVisible=false,MultiSelect=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.DisplayedCells,AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCells,ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize,Height=Math.Max(220,content.ClientSize.Height-270),BackgroundColor=Color.White,EnableHeadersVisualStyles=false,DataSource=data.DefaultView};
        view.ColumnHeadersDefaultCellStyle.BackColor=Navy;view.ColumnHeadersDefaultCellStyle.ForeColor=Color.White;view.DefaultCellStyle.Padding=new Padding(5,4,5,4);
        void HideInternal(){foreach(var name in new[]{"rid","iid","rev","code","metro","review","effective","cal","handed","received","condition","damage","notes"})if(view.Columns[name] is DataGridViewColumn c)c.Visible=false;}
        view.DataBindingComplete+=(s,e)=>HideInternal();
        void Filter()
        {
            receiptFilter=Convert.ToString(filter.SelectedItem)??"Otvorené";
            string status=receiptFilter=="Otvorené"?"code NOT IN ('released','cancelled')":receiptFilter=="Vydané / stornované"?"code IN ('released','cancelled')":"1=1";
            // Literal substring matching avoids DataView expression metacharacters.
            receiptSearch=searchBox.Text;
            var raw=receiptSearch.Trim();
            data.DefaultView.RowFilter=status;
            if(raw.Length>0){
                var keys=data.AsEnumerable().Where(r=>new[]{"Číslo príjmu","ID meradla","Meradlo"}.Any(k=>(Convert.ToString(r[k])??"").Contains(raw,StringComparison.CurrentCultureIgnoreCase))).Select(r=>$"(rid={r["rid"]} AND iid={r["iid"]})").ToArray();
                data.DefaultView.RowFilter=status+" AND ("+(keys.Length==0?"1=0":string.Join(" OR ",keys))+")";
            }
        }
        filter.SelectedIndexChanged+=(s,e)=>Filter();searchBox.TextChanged+=(s,e)=>Filter();
        DataRow Pick()=>view.CurrentRow?.DataBoundItem is DataRowView row?row.Row:throw new InvalidOperationException("Vyberte položku príjmu.");
        string S(DataRow r,string col)=>Convert.ToString(r[col])??"";
        var actions=new FlowLayoutPanel{AutoSize=true,WrapContents=true};
        actions.Controls.Add(ActionButton("Otvoriť / upraviť",()=>EditReceiptForm(Pick())));
        actions.Controls.Add(ActionButton("Zmeniť stav",()=>ReceiptTransitionForm(Pick())));
        actions.Controls.Add(ActionButton("Nová kalibrácia",()=>NewCalibration(S(Pick(),"ID meradla"))));
        actions.Controls.Add(ActionButton("Priložiť certifikát",()=>UploadAttachment(S(Pick(),"ID meradla"))));
        actions.Controls.Add(ActionButton("Vydať meradlo",()=>ReceiptReleaseForm(Pick())));
        actions.Controls.Add(ActionButton("História",()=>{ReceiptHistory(Pick());return Task.CompletedTask;}));
        Put(stack,actions);Put(stack,view);HideInternal();Filter();
        view.CellDoubleClick+=async(s,e)=>{if(e.RowIndex<0||busy)return;try{await EditReceiptForm(Pick());}catch(Exception ex){UiLanguage.Message(this,ex.Message,"VCK-METROLOGY CENTER");}};
        view.Disposed+=(s,e)=>data.Dispose();
    }
    static string MetroText(string s)=>s switch{"approved"=>"Schválené na používanie","prohibited"=>"NEPOUŽÍVAŤ – červená zóna","valid"=>"Platné","failed"=>"NEVYHOVUJE – NEPOUŽÍVAŤ","restricted"=>"Obmedzené použitie","invalid"=>"Neplatné","in_calibration"=>"V kalibrácii / na kontrole","retired"=>"Vyradené",_=>"Neoverené"};
    async Task ReceiptSave(EntryDialog f,Func<Action> capture)
    {
        // Preserve the filled form on validation or transaction failures.
        while(f.ShowDialog(this)==DialogResult.OK)
        {
            try{var write=capture();await AfterWrite(write);return;}
            catch(Exception ex){UiLanguage.Message(this,ex.Message,"VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Warning);f.DialogResult=DialogResult.None;}
        }
    }
    Task NewReceipt()=>NewReceiptCore(false);
    async Task NewReceiptCore(bool createNew)
    {
        const string sql="SELECT i.asset_id,i.name,d.name AS department FROM instrument i JOIN department d ON d.id=i.department_id WHERE i.metrological_state<>'retired' ORDER BY i.asset_id";
        using var initial=File.Exists(Database)?Query(sql):new DataTable();
        string? created=null;
        if(createNew||initial.Rows.Count==0)
        {
            if(!createNew&&UiLanguage.Message(this,"Nie sú dostupné meradlá. Založiť nové meradlo a pokračovať príjmom?","Nový príjem",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
            created=await CreateInstrumentFromForm();
            if(created==null)return;
        }
        using var data=Query(sql);
        if(data.Rows.Count==0)throw new InvalidOperationException("Nie sú dostupné meradlá.");
        using var f=new EntryDialog("Nový príjem",uiZoom);
        f.DateField("date","Dátum prijatia *");f.TextField("handed","Odovzdal *");f.TextField("received","Prevzal *",Environment.UserName);
        f.Choice("action","Požadovaný úkon *",LocalRecords.ReceiptActions);
        f.Choice("condition","Stav pri prijatí *",LocalRecords.IntakeConditions);
        f.TextField("damage","Poškodenie / stav");f.TextField("notes","Poznámka");
        f.Section("Meradlá");
        var map=data.AsEnumerable().ToDictionary(r=>$"{r["asset_id"]} | {r["name"]} | {r["department"]}",r=>Convert.ToString(r["asset_id"])!);
        f.CheckedChoices("assets","Vyberte meradlá z jedného oddelenia",map.Keys);
        if(created!=null){var key=map.FirstOrDefault(x=>x.Value==created).Key;if(key!=null)f.SelectCheckedValue("assets",key);}
        while(f.ShowDialog(this)==DialogResult.OK)
        {
            try{
                var x=new ReceiptInput(f.CheckedValues("assets").Select(k=>map[k]).ToArray(),f.Date("date"),f.Value("handed"),f.Value("received"),f.Value("action"),f.Value("condition"),f.Value("damage"),f.Value("notes"));
                await AfterWrite(()=>LocalRecords.AddReceipt(Database,x));return;
            }catch(Exception ex){UiLanguage.Message(this,ex.Message,"VCK-METROLOGY CENTER",MessageBoxButtons.OK,MessageBoxIcon.Warning);f.DialogResult=DialogResult.None;}
        }
    }
    static long RId(DataRow r)=>Convert.ToInt64(r["rid"]);static long IId(DataRow r)=>Convert.ToInt64(r["iid"]);static long Rev(DataRow r)=>Convert.ToInt64(r["rev"]);
    async Task EditReceiptForm(DataRow r)
    {
        string S(string c)=>Convert.ToString(r[c])??"";
        bool closed=S("code") is "released" or "cancelled";
        using var f=new EntryDialog("Karta príjmu",uiZoom,readOnly:closed);
        f.ReadField("number","Číslo príjmu",S("Číslo príjmu"));f.ReadField("asset","Meradlo",S("ID meradla")+" | "+S("Meradlo"));
        f.ReadField("state","Stav",S("Stav"));f.ReadField("department","Oddelenie",S("Oddelenie"));
        f.TextField("handed","Odovzdal *",S("handed"));f.TextField("received","Prevzal *",S("received"));
        f.TextField("condition","Stav pri prijatí *",S("condition"));f.TextField("damage","Poškodenie",S("damage"));f.TextField("notes","Poznámka",S("notes"));
        if(closed){f.ShowDialog(this);return;}
        f.TextField("reason","Dôvod zmeny *");
        await ReceiptSave(f,()=>{
            var path=Database;var rid=RId(r);var iid=IId(r);var rev=Rev(r);
            var handed=f.Value("handed");var received=f.Value("received");var condition=f.Value("condition");var damage=f.Value("damage");var notes=f.Value("notes");var reason=f.Value("reason");
            return ()=>LocalRecords.EditReceipt(path,rid,iid,rev,handed,received,condition,damage,notes,reason);
        });
    }
    async Task ReceiptTransitionForm(DataRow r)
    {
        var states=LocalRecords.NextReceiptStates(Convert.ToString(r["code"])??"");
        if(states.Length==0)throw new InvalidOperationException("Uzavretá položka sa nedá meniť.");
        using var f=new EntryDialog("Spracovanie príjmu",uiZoom);
        f.ReadField("asset","Meradlo",Convert.ToString(r["ID meradla"])??"");
        var map=states.ToDictionary(LocalRecords.ReceiptState,x=>x);
        f.Choice("state","Nový stav *",map.Keys);f.TextField("reason","Dôvod / poznámka * (pri externom uveďte dodávateľa alebo zásielku)");
        using var cals=Query("SELECT c.id,c.calibration_date,coalesce(c.certificate_number,'') AS cert,c.result FROM calibration c JOIN instrument i ON i.id=c.instrument_id WHERE i.asset_id=$asset ORDER BY c.calibration_date DESC,c.id DESC",Convert.ToString(r["ID meradla"]));
        var choices=cals.AsEnumerable().ToDictionary(x=>$"{x["calibration_date"]} | {x["cert"]} | {x["result"]} | #{x["id"]}",x=>Convert.ToInt64(x["id"]));
        f.Choice("cal","Kalibrácia (pri pripravení na výdaj)",new[]{"Bez kalibrácie"}.Concat(choices.Keys));
        await ReceiptSave(f,()=>{
            var path=Database;var rid=RId(r);var iid=IId(r);var rev=Rev(r);var next=map[f.Value("state")];var reason=f.Value("reason");
            long? cal=choices.TryGetValue(f.Value("cal"),out var c)?c:null;
            return ()=>LocalRecords.TransitionReceipt(path,rid,iid,rev,next,reason,cal);
        });
    }
    async Task ReceiptReleaseForm(DataRow r)
    {
        if(Convert.ToString(r["code"])!="ready")throw new InvalidOperationException("Najprv zmeňte stav na Pripravené na výdaj.");
        using var f=new EntryDialog("Výdaj meradla",uiZoom);
        f.ReadField("asset","Meradlo",Convert.ToString(r["ID meradla"])??"");f.ReadField("state","Výsledok kalibrácie",MetroText(Convert.ToString(r["metro"])??""));f.ReadField("review","Manuálne posúdenie",MetroText(Convert.ToString(r["review"])??""));
        f.DateField("date","Dátum výdaja *");f.TextField("issued","Vydal *",Environment.UserName);f.TextField("returned","Prevzal späť *");f.TextField("notes","Poznámka / dôvod výdaja");
        f.Choice("ack","Potvrdenie obmedzenia pri neschválenom alebo nevyhovujúcom meradle",["Nie","Áno – odovzdané s upozornením NEPOUŽÍVAŤ / obmedzenie"]);
        await ReceiptSave(f,()=>{
            var path=Database;var rid=RId(r);var iid=IId(r);var rev=Rev(r);var date=f.Date("date");var issued=f.Value("issued");var returned=f.Value("returned");var notes=f.Value("notes");var ack=f.Value("ack").StartsWith("Áno");
            return ()=>LocalRecords.ReleaseReceipt(path,rid,iid,rev,date,issued,returned,notes,ack);
        });
    }
    void ReceiptHistory(DataRow r)
    {
        // IDs originate from the typed database row, not user-entered text.
        using var data=Query($"SELECT occurred_at,actor,old_state,new_state,reason FROM receipt_work_event WHERE receipt_id={RId(r)} AND instrument_id={IId(r)} ORDER BY id");
        using var f=new EntryDialog("História príjmu",uiZoom,readOnly:true);
        f.ReadField("asset","Meradlo",Convert.ToString(r["ID meradla"])??"");
        if(data.Rows.Count==0)f.ReadField("empty","História","Importovaný záznam bez podrobnej histórie udalostí.");
        int n=0;foreach(DataRow item in data.Rows)f.ReadField("event"+n++,Convert.ToString(item["occurred_at"])??"",LocalRecords.ReceiptState(Convert.ToString(item["new_state"])??"")+" | "+item["actor"]+" | "+item["reason"]);
        f.ShowDialog(this);
    }
}
